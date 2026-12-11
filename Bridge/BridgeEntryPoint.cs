using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using LSPD_First_Response.Mod.API;
using Rage;
using AdvancedK9.Mdt;
using Rage.Native;

namespace AdvancedK9.LSPDFRBridge
{
    public sealed partial class EntryPoint : Plugin
    {
        private volatile bool _running;
        private static readonly string DirectoryPath=Path.Combine("Plugins","LSPDFR","AdvancedK9");
        private static readonly string StatePath=Path.Combine(DirectoryPath,"CompatibilityBridge.state");
        private static readonly string TempPath=StatePath+".tmp";
        private static readonly string RequestPath=Path.Combine(DirectoryPath,"CompatibilityBridge.request");
        private static readonly string CalloutStatePath=Path.Combine(DirectoryPath,"CalloutBridge.state");
        private static readonly string CalloutTempPath=CalloutStatePath+".tmp";
        private static readonly string CalloutRequestPath=Path.Combine(DirectoryPath,"CalloutBridge.request");
        private static readonly string[] VehicleNames={"GetActiveStopVehicle","GetCurrentStopVehicle","GetTrafficStopVehicle","GetPulloverVehicle","ActiveStopVehicle","CurrentStopVehicle","TrafficStopVehicle","PulloverVehicle","ContextVehicle","SelectedVehicle"};
        private static readonly string[] PedNames={"GetActiveInteractionPed","GetCurrentStopPed","GetStoppedPed","GetSelectedPed","ActiveInteractionPed","CurrentStopPed","StoppedPed","ContextPed","SelectedPed"};
        private static readonly string[] PursuitNames={"GetActivePursuitSuspect","GetCurrentPursuitSuspect","ActivePursuitSuspect","CurrentPursuitSuspect","GetSuspect","PursuitSuspect"};
        private static string _lastActionRequestId="",_actionRequestId="",_actionSink="",_actionDetail="";
        private static string _lastQueryRequestId="",_queryRequestId="",_queryHandle="",_queryData="",_querySource="";
        private static bool _actionSucceeded;
        private sealed class K9PhysicalCustody
        {
            public Ped Patient;
            public AdvancedK9.Runtime.PedIdentity Identity;
            public bool? OriginalExcluded,OriginalKeep;
            public int? OriginalResistance,OriginalSurrender;
            public object OriginalAction;
            public bool PursuitAiChanged,OriginalPursuitAiDisabled,StopRequested;
            public DateTime ExpiresUtc;
        }
        private static readonly Dictionary<PoolHandle,K9PhysicalCustody> K9PhysicalHolds=new Dictionary<PoolHandle,K9PhysicalCustody>();
        private static bool _queryAvailable;
        private static string _surfaceSignature="";
        private static readonly Dictionary<string,Type[]> TypeCache=new Dictionary<string,Type[]>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string,PendingOfficerSearch> PendingOfficerSearches=new Dictionary<string,PendingOfficerSearch>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> InitializedPrSearchInventories=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static DateTime _nextOfficerSearchReconciliationUtc=DateTime.MinValue;
        private static string _calloutRequestId="",_calloutResult="",_custodyOwner="None",_custodyStage="None",_transportStage="NotRequested",_transportProvider="None";
        private static int _observedPedHandle;
        private static bool _prOwnershipSticky;
        private static float _calloutTargetX,_calloutTargetY,_calloutTargetZ;
        private static bool _calloutTargetDeceased;

        public override void Initialize()
        {
            _running=true;
            GameFiber.StartNew(Run,"AdvancedK9 LSPDFR compatibility bridge");
        }

        private void Run()
        {
            Game.LogTrivial("AdvancedK9 bridge: started inside the LSPDFR plugin AppDomain.");
            while(_running)
            {
                try{Publish();}catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge publish error: "+ex.Message);}
                GameFiber.Sleep(1000);
            }
        }

        public override void Finally()
        {
            _running=false;
            foreach(var hold in K9PhysicalHolds.Values.ToArray())RestoreK9PhysicalCustody(Find("PolicingRedefined","Policing Redefined"),hold,true);
            K9PhysicalHolds.Clear();WatchedSuspects.Clear();MedicalRemovals.Clear();PatientCustodyIds.Clear();
            try{if(File.Exists(StatePath))File.Delete(StatePath);if(File.Exists(TempPath))File.Delete(TempPath);if(File.Exists(RequestPath))File.Delete(RequestPath);if(File.Exists(CalloutStatePath))File.Delete(CalloutStatePath);if(File.Exists(CalloutTempPath))File.Delete(CalloutTempPath);if(File.Exists(CalloutRequestPath))File.Delete(CalloutRequestPath);}catch{}
        }

        private static void Publish()
        {
            Assembly pr=Find("PolicingRedefined","Policing Redefined"),cdf=Find("CommonDataFramework"),stp=Find("StopThePed","Stop The Ped","STP"),nexus=Find("NexusMDT");
            var active=(pr!=null||cdf!=null)?new[]{pr,cdf}.Where(a=>a!=null).ToArray():stp!=null?new[]{stp}:Array.Empty<Assembly>();
            ProcessMedicalPursuitHandoffs();
            var request=ReadRequest();
            string surfaceSignature=(cdf==null?"":cdf.FullName)+"|"+(pr==null?"":pr.FullName)+"|"+(nexus==null?"":nexus.FullName);
            if(surfaceSignature!=_surfaceSignature){LogIntegrationSurfaces(cdf,pr,nexus);_surfaceSignature=surfaceSignature;}
            Vehicle vehicle=FindEntity<Vehicle>(active,VehicleNames);Ped ped=FindEntity<Ped>(active,PedNames);Ped pursuit=FindEntity<Ped>(active,PursuitNames);
            string vehicleData=Flatten(GetRecord(active,vehicle),0,new HashSet<object>(ReferenceComparer.Instance));
            string pedData=Flatten(GetRecord(active,ped),0,new HashSet<object>(ReferenceComparer.Instance));
            Entity query=FindRequestedEntity(request);
            ProcessInventoryQuery(request,cdf,pr,query);
            ProcessK9Indication(request,nexus,pr,query);
            ObserveK9ProviderOwnership(pr);
            ProcessK9CustodyControl(request,pr,query as Ped);
            ProcessPatientCustodyRequests(pr);
            foreach(var pair in K9PhysicalHolds.ToArray())
                if(!pair.Value.Identity.Matches(pair.Value.Patient)||DateTime.UtcNow>pair.Value.ExpiresUtc)
                {
                    RestoreK9PhysicalCustody(pr,pair.Value,true);K9PhysicalHolds.Remove(pair.Key);
                    Game.LogTrivial("AdvancedK9 bridge: expired/unavailable K9 patient hold released; per-ped pursuit AI and temporary controls restored.");
                }
            ProcessBiteMdtReports(nexus);
            ProcessPendingOfficerSearches(pr,nexus);
            ProcessCalloutBridge(pr,stp);
            var lines=new[]{
                "Protocol=2",
                "HeartbeatUtcTicks="+DateTime.UtcNow.Ticks,
                "PR="+(pr!=null),"PRVersion="+VersionOf(pr),
                "CDF="+(cdf!=null),"CDFVersion="+VersionOf(cdf),
                "NexusMDT="+(nexus!=null),"NexusMDTVersion="+VersionOf(nexus),
                "STP="+(stp!=null),"STPVersion="+VersionOf(stp),
                "ActiveVehicleHandle="+HandleOf(vehicle),
                "ActivePedHandle="+HandleOf(ped),
                "PursuitPedHandle="+HandleOf(pursuit),
                "ActiveVehicleData="+Encode(vehicleData),
                "ActivePedData="+Encode(pedData),
                "QueryRequestId="+_queryRequestId,
                "QueryHandle="+_queryHandle,
                "QueryAvailable="+_queryAvailable,
                "QuerySource="+_querySource,
                "QueryData="+Encode(_queryData),
                "ActionRequestId="+_actionRequestId,
                "ActionSucceeded="+_actionSucceeded,
                "ActionSink="+_actionSink,
                "K9ArrestingPedHandles="+string.Join(",",WatchedSuspects.Values.Where(w=>w.State=="Arresting"||w.State=="Cuffed").Select(w=>w.Ped.Handle.ToString())),
                "K9ProviderStates="+K9ProviderStates(),
                "ActionDetail="+Encode(_actionDetail)
            };
            if(!Directory.Exists(DirectoryPath))Directory.CreateDirectory(DirectoryPath);
            File.WriteAllLines(TempPath,lines);
            File.Copy(TempPath,StatePath,true);File.Delete(TempPath);
        }

        private static void ProcessCalloutBridge(Assembly pr,Assembly stp)
        {
            IDictionary<string,string> request=ReadMap(CalloutRequestPath);
            string requestId=Read(request,"RequestId"),action=Read(request,"Action");
            int requestedHandle;int.TryParse(Read(request,"PedHandle"),out requestedHandle);
            float.TryParse(Read(request,"TargetX"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out _calloutTargetX);
            float.TryParse(Read(request,"TargetY"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out _calloutTargetY);
            float.TryParse(Read(request,"TargetZ"),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out _calloutTargetZ);
            bool.TryParse(Read(request,"TargetDeceased"),out _calloutTargetDeceased);
            if(requestedHandle>0&&requestedHandle!=_observedPedHandle){_observedPedHandle=requestedHandle;_prOwnershipSticky=false;_custodyOwner="None";_custodyStage="None";_transportStage="NotRequested";_transportProvider="None";}
            Ped target=World.GetAllPeds().FirstOrDefault(p=>p!=null&&p.Exists()&&HandleOf(p)==_observedPedHandle.ToString());
            bool arrested=false,arresting=false;
            if(target!=null&&target.Exists())
            {
                try{arrested=Rage.Native.NativeFunction.Natives.IS_PED_CUFFED<bool>(target)||Rage.Native.NativeFunction.Natives.IS_PED_HANDCUFFED<bool>(target);arresting=arrested||Rage.Native.NativeFunction.Natives.IS_PED_BEING_ARRESTED<bool>(target);}catch{}
                arrested=arrested||TryLspdfrCustody(target,"IsPedArrested");arresting=arresting||TryLspdfrCustody(target,"IsPedGettingArrested");
                if(pr!=null&&TryAssemblyCustody(pr,target))_prOwnershipSticky=true;
                if(_prOwnershipSticky){_custodyOwner="Policing Redefined";_custodyStage=arrested?"InCustody":"ArrestInProgress";}
                else if(arresting||arrested){_custodyOwner="LSPDFR";_custodyStage=arrested?"InCustody":"ArrestInProgress";}
                if(Rage.Native.NativeFunction.Natives.IS_PED_IN_ANY_VEHICLE<bool>(target,false))_transportStage="Loaded";
            }
            if(!string.IsNullOrWhiteSpace(requestId)&&requestId!=_calloutRequestId)
            {
                _calloutRequestId=requestId;_calloutResult="Observed";
                if(action.Equals("RequestTransport",StringComparison.OrdinalIgnoreCase))
                {
                    Assembly provider=_prOwnershipSticky?pr:(_custodyOwner=="Stop The Ped"?stp:null);
                    _transportProvider=_prOwnershipSticky?"Policing Redefined":provider==stp?"Stop The Ped":"LSPDFR";
                    bool requested=provider!=null&&TryRequestProviderTransport(provider,target);
                    _transportStage=requested?"Requested":"Unavailable";_calloutResult=requested?"TransportRequested":"TransportSurfaceUnavailable";
                }
            }
            var lines=new[]{"Protocol=2","HeartbeatUtcTicks="+DateTime.UtcNow.Ticks,"RequestId="+_calloutRequestId,"Result="+_calloutResult,"ObservedPedHandle="+_observedPedHandle,"CustodyOwner="+_custodyOwner,"CustodyStage="+_custodyStage,"TransportProvider="+_transportProvider,"TransportStage="+_transportStage,"TargetX="+_calloutTargetX.ToString(System.Globalization.CultureInfo.InvariantCulture),"TargetY="+_calloutTargetY.ToString(System.Globalization.CultureInfo.InvariantCulture),"TargetZ="+_calloutTargetZ.ToString(System.Globalization.CultureInfo.InvariantCulture),"TargetDeceased="+_calloutTargetDeceased};
            if(!Directory.Exists(DirectoryPath))Directory.CreateDirectory(DirectoryPath);File.WriteAllLines(CalloutTempPath,lines);File.Copy(CalloutTempPath,CalloutStatePath,true);File.Delete(CalloutTempPath);
        }

        private static IDictionary<string,string> ReadMap(string path)
        {
            try{return !File.Exists(path)?new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase):File.ReadAllLines(path).Select(line=>new{line,split=line.IndexOf('=')}).Where(x=>x.split>0).ToDictionary(x=>x.line.Substring(0,x.split),x=>x.line.Substring(x.split+1),StringComparer.OrdinalIgnoreCase);}catch{return new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);}
        }

        private static bool TryLspdfrCustody(Ped target,string name)
        {
            try{MethodInfo method=typeof(Functions).GetMethod(name,BindingFlags.Public|BindingFlags.Static);return method!=null&&(bool)method.Invoke(null,new object[]{target});}catch{return false;}
        }

        private static bool TryAssemblyCustody(Assembly assembly,Ped target)
        {
            string[] names={"IsPedArrested","IsArrested","IsPedCuffed","HasCustodyOfPed","IsPedInCustody"};
            foreach(Type type in Types(new[]{assembly}))foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance).Where(m=>names.Any(n=>m.Name.Equals(n,StringComparison.OrdinalIgnoreCase))&&m.ReturnType==typeof(bool)))
            {object instance=null;if(!method.IsStatic&&!TryGetPublicSingleton(type,out instance))continue;ParameterInfo[] p=method.GetParameters();if(p.Length!=1||!p[0].ParameterType.IsInstanceOfType(target))continue;try{if((bool)method.Invoke(instance,new object[]{target}))return true;}catch{}}
            return false;
        }

        private static bool TryRequestProviderTransport(Assembly assembly,Ped target)
        {
            string[] names={"RequestPoliceTransport","RequestPrisonerTransport","CallPoliceTransport","RequestTransport"};
            foreach(Type type in Types(new[]{assembly}))foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance).Where(m=>names.Any(n=>m.Name.Equals(n,StringComparison.OrdinalIgnoreCase))))
            {
                object instance=null;if(!method.IsStatic&&!TryGetPublicSingleton(type,out instance))continue;ParameterInfo[] p=method.GetParameters();object[] args=new object[p.Length];bool valid=true;
                for(int i=0;i<p.Length;i++){Type t=p[i].ParameterType;if(target!=null&&t.IsInstanceOfType(target))args[i]=target;else if(t==typeof(bool))args[i]=i==0;else if(t.IsEnum){string code2=Enum.GetNames(t).FirstOrDefault(n=>n.Equals("Code2",StringComparison.OrdinalIgnoreCase));args[i]=Enum.Parse(t,code2??Enum.GetNames(t)[0]);}else if(t==typeof(Vector3))args[i]=target==null?Game.LocalPlayer.Character.Position:target.Position;else if(p[i].HasDefaultValue)args[i]=p[i].DefaultValue;else{valid=false;break;}}
                if(!valid)continue;try{object result=method.Invoke(instance,args);if(method.ReturnType==typeof(bool)&&(bool)result==false)continue;Game.LogTrivial("AdvancedK9 bridge: provider transport requested through "+type.FullName+"."+method.Name+".");return true;}catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: transport surface rejected request: "+Unwrap(ex).Message);}
            }
            return false;
        }

        private static Dictionary<string,string> ReadRequest()
        {
            try
            {
                if(!File.Exists(RequestPath))return new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                return File.ReadAllLines(RequestPath).Select(line=>new{line,split=line.IndexOf('=')}).Where(x=>x.split>0).ToDictionary(x=>x.line.Substring(0,x.split),x=>x.line.Substring(x.split+1),StringComparer.OrdinalIgnoreCase);
            }
            catch{return new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);}
        }

        private static Entity FindRequestedEntity(IDictionary<string,string> request)
        {
            string handle=Read(request,"Handle"),type=Read(request,"Type");if(string.IsNullOrWhiteSpace(handle))return null;
            if(type.Equals("Vehicle",StringComparison.OrdinalIgnoreCase))return World.GetAllVehicles().FirstOrDefault(v=>v!=null&&v.Exists()&&v.Handle.ToString()==handle);
            return World.GetAllPeds().FirstOrDefault(p=>p!=null&&p.Exists()&&p.Handle.ToString()==handle);
        }

        private static void ProcessInventoryQuery(IDictionary<string,string> request,Assembly cdf,Assembly pr,Entity query)
        {
            if(!Read(request,"Action").Equals("InventoryQuery",StringComparison.OrdinalIgnoreCase))return;
            string id=Read(request,"RequestId");if(string.IsNullOrWhiteSpace(id)||id==_lastQueryRequestId)return;
            _lastQueryRequestId=_queryRequestId=id;_queryHandle=Read(request,"Handle");_queryData="";_querySource="Requested entity unavailable";_queryAvailable=false;
            if(query!=null&&query.Exists())_queryData=GetUnifiedInventory(ReadBool(request,"UseCdfInventory",true)?cdf:null,pr,query,out _querySource,out _queryAvailable);
        }

        private static void ProcessK9CustodyControl(IDictionary<string,string> request,Assembly pr,Ped target)
        {
            if(!Read(request,"Action").Equals("K9CustodyControl",StringComparison.OrdinalIgnoreCase))return;
            string id=Read(request,"RequestId");if(string.IsNullOrWhiteSpace(id)||id==_lastActionRequestId)return;
            _lastActionRequestId=_actionRequestId=id;_actionSucceeded=false;_actionSink="Policing Redefined public PedAPI";
            string phase=Read(request,"Phase");if(string.IsNullOrWhiteSpace(phase))phase="BiteHold";
            AdvancedK9.Runtime.PedIdentity identity;if(!AdvancedK9.Runtime.PedIdentity.TryCapture(target,out identity)){_actionDetail="K9 custody target invalid/zero address for phase "+phase;return;}
            if(phase=="EmsPursuitHandoff")
            {
                if(Read(request,"Address")!=identity.Address.ToString()||Read(request,"Model")!=identity.Model.ToString())return;
                _actionSucceeded=EndMedicalPursuit(target,out _actionDetail);
                Game.LogTrivial("AdvancedK9 EMS pursuit handoff: ped="+identity.Handle+"; "+_actionDetail);
                return;
            }
            if(MedicalOwnsIdentity(identity))
            {
                K9PhysicalCustody prior;
                if(K9PhysicalHolds.TryGetValue(target.Handle,out prior))
                {RestoreK9PhysicalCustody(pr,prior,true,true);K9PhysicalHolds.Remove(target.Handle);}
                _actionSucceeded=true;_actionDetail="EMS owns patient; stale police refresh/release ignored, prior flee/combat action not restored.";return;
            }
            WatchSuspect(target);
            bool terminal=BiteCustodyPolicy.IsTerminal(phase);
            K9PhysicalCustody hold;
            if(terminal)
            {
                if(K9PhysicalHolds.TryGetValue(target.Handle,out hold))
                {
                    RestoreK9PhysicalCustody(pr,hold,true,phase=="Cuffed"||phase=="Arresting");K9PhysicalHolds.Remove(target.Handle);
                }
                _actionSucceeded=true;_actionDetail="phase="+phase+"; temporary K9 controls restored; no new stop registered";return;
            }
            WatchedSuspect provider;if(WatchedSuspects.TryGetValue(target.Handle,out provider)&&provider.State!="None"){_actionDetail="External provider owns suspect; stale K9 hold refresh ignored";return;}
            if(!BiteCustodyPolicy.IsHeld(phase)){_actionDetail="Unknown K9 custody phase rejected: "+phase;return;}
            if(!K9PhysicalHolds.TryGetValue(target.Handle,out hold))
            {
                hold=new K9PhysicalCustody{Patient=target,Identity=identity,
                    OriginalExcluded=ReadPrPedValue(pr,"GetIsPedExcludedFromCustomPursuitAttributes",target) as bool?,
                    OriginalKeep=ReadPrPedValue(pr,"GetKeepResistanceAction",target) as bool?,
                    OriginalResistance=ReadPrPedValue(pr,"GetPedResistanceChance",target) as int?,
                    OriginalSurrender=ReadPrPedValue(pr,"GetPedSurrenderChance",target) as int?,
                    OriginalAction=ReadPrPedValue(pr,"GetPedResistanceAction",target),
                    OriginalPursuitAiDisabled=(ReadLspdfrPedValue("GetPursuitDisableAIForPed",target) as bool?)??false};
                K9PhysicalHolds[target.Handle]=hold;
            }
            // A short lease prevents a vanished/crashed controller retaining a
            // per-ped pursuit override indefinitely. The core refreshes every 4s.
            hold.ExpiresUtc=DateTime.UtcNow.AddSeconds(15);
            hold.PursuitAiChanged=TryLspdfrPedToggle("SetPursuitDisableAIForPed",target,true)||hold.PursuitAiChanged;
            bool excluded=pr!=null&&TryInvokeExactPrPedApi(pr,"SetIsPedExcludedFromCustomPursuitAttributes",target,true,null);
            bool intercepted=false; // Do not change PR arrest interception policy.
            bool resistance=pr!=null&&TryInvokeExactPrPedApi(pr,"SetPedResistanceChance",target,null,0);
            bool surrender=pr!=null&&TryInvokeExactPrPedApi(pr,"SetPedSurrenderChance",target,null,100);
            bool action=pr!=null&&TryInvokePrResistanceNone(pr,target);
            // A treated patient is not automatically a PR stopped ped. The
            // external interaction/arrest must be observed, never manufactured.
            bool registerStop=false;
            bool stopped=(ReadPrPedValue(pr,"IsPedStopped",target) as bool?)==true;
            _actionSucceeded=hold.PursuitAiChanged||(excluded&&intercepted);
            _actionDetail="phase="+phase+", stopRequested="+registerStop+", stopped="+stopped+", perPedPursuitAi="+hold.PursuitAiChanged+", excludeCustomPursuit="+excluded+", arrestIntercept="+intercepted+", resistance0="+resistance+", surrender100="+surrender+", resistanceActionNone="+action;
            Game.LogTrivial("AdvancedK9 bridge: K9 physical custody "+(_actionSucceeded?"applied":"partially applied")+" for ped "+target.Handle+"; "+_actionDetail+". Arrest remains pending real cuffs.");
        }

        private static object ReadPrPedValue(Assembly pr,string name,Ped target)
        {
            AdvancedK9.Runtime.PedIdentity identity;if(pr==null||!AdvancedK9.Runtime.PedIdentity.TryCapture(target,out identity))return null;
            foreach(Type type in Types(new[]{pr}).Where(t=>t.Name.Equals("PedAPI",StringComparison.OrdinalIgnoreCase)))
                foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name==name))
                {
                    var parameters=method.GetParameters();
                    if(parameters.Length!=1||!parameters[0].ParameterType.IsInstanceOfType(target))continue;
                    try{return method.Invoke(null,new object[]{target});}catch{}
                }
            return null;
        }

        private static object ReadLspdfrPedValue(string name,Ped target)
        {
            foreach(MethodInfo method in typeof(Functions).GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name==name))
            {
                var p=method.GetParameters();if(p.Length!=1||!p[0].ParameterType.IsInstanceOfType(target))continue;
                try{return method.Invoke(null,new object[]{target});}catch{}
            }
            return null;
        }

        private static bool TryLspdfrPedToggle(string name,Ped target,bool value)
        {
            foreach(MethodInfo method in typeof(Functions).GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name==name))
            {
                var p=method.GetParameters();
                if(p.Length!=2||!p[0].ParameterType.IsInstanceOfType(target)||p[1].ParameterType!=typeof(bool))continue;
                try{object result=method.Invoke(null,new object[]{target,value});return method.ReturnType!=typeof(bool)||(bool)result;}
                catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: per-ped pursuit AI toggle rejected: "+Unwrap(ex).Message);return false;}
            }
            return false;
        }

        private static void RestoreK9PhysicalCustody(Assembly pr,K9PhysicalCustody hold,bool releaseNative,bool providerHandoff=false)
        {
            try
            {
            Ped target=hold.Patient;if(hold.Identity==null||!hold.Identity.Matches(target))return;
            if(hold.PursuitAiChanged)TryLspdfrPedToggle("SetPursuitDisableAIForPed",target,hold.OriginalPursuitAiDisabled);
            if(pr!=null)
            {
                if(hold.OriginalExcluded.HasValue)TryInvokeExactPrPedApi(pr,"SetIsPedExcludedFromCustomPursuitAttributes",target,hold.OriginalExcluded.Value,null);
                TryInvokeExactPrPedApi(pr,"SetKeepResistanceAction",target,false,null);
                if(!providerHandoff&&hold.OriginalAction!=null)
                    foreach(Type type in Types(new[]{pr}).Where(t=>t.Name=="PedAPI"))
                    foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name=="SetPedResistanceAction"))
                    {
                        var p=method.GetParameters();if(p.Length!=2||!p[0].ParameterType.IsInstanceOfType(target)||!p[1].ParameterType.IsInstanceOfType(hold.OriginalAction))continue;
                        try{method.Invoke(null,new[]{(object)target,hold.OriginalAction});break;}catch{}
                    }
                if(hold.OriginalKeep.HasValue)TryInvokeExactPrPedApi(pr,"SetKeepResistanceAction",target,hold.OriginalKeep.Value,null);
                if(!providerHandoff&&hold.OriginalResistance.HasValue)TryInvokeExactPrPedApi(pr,"SetPedResistanceChance",target,null,hold.OriginalResistance.Value);
                if(!providerHandoff&&hold.OriginalSurrender.HasValue)TryInvokeExactPrPedApi(pr,"SetPedSurrenderChance",target,null,hold.OriginalSurrender.Value);
            }
            if(releaseNative)NativeFunction.Natives.FREEZE_ENTITY_POSITION(target,false);
            }
            catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: invalid custody restore retired without retry: "+ex.GetType().Name);}
        }

        private static bool TryInvokeExactPrPedApi(Assembly pr,string methodName,Ped target,bool? booleanValue,int? integerValue)
        {
            AdvancedK9.Runtime.PedIdentity identity;if(!AdvancedK9.Runtime.PedIdentity.TryCapture(target,out identity))return false;
            foreach(Type type in Types(new[]{pr}).Where(t=>t.Name.Equals("PedAPI",StringComparison.OrdinalIgnoreCase)||(t.FullName??"").EndsWith(".PedAPI",StringComparison.OrdinalIgnoreCase)))
            foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name.Equals(methodName,StringComparison.OrdinalIgnoreCase)))
            {
                ParameterInfo[] p=method.GetParameters();object[] args=new object[p.Length];bool valid=true;
                for(int i=0;i<p.Length;i++)
                {
                    if(p[i].ParameterType.IsInstanceOfType(target))args[i]=target;
                    else if(p[i].ParameterType==typeof(bool)&&booleanValue.HasValue)args[i]=booleanValue.Value;
                    else if(p[i].ParameterType==typeof(int)&&integerValue.HasValue)args[i]=integerValue.Value;
                    else if(p[i].HasDefaultValue)args[i]=p[i].DefaultValue;
                    else{valid=false;break;}
                }
                if(!valid)continue;
                try{object result=method.Invoke(null,args);return method.ReturnType!=typeof(bool)||(bool)result;}catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: PR PedAPI."+methodName+" rejected K9 custody update: "+Unwrap(ex).Message);}
            }
            return false;
        }

        private static bool TryInvokePrResistanceNone(Assembly pr,Ped target)
        {
            object current=ReadPrPedValue(pr,"GetPedResistanceAction",target);
            if(current!=null&&current.ToString().Equals("None",StringComparison.OrdinalIgnoreCase))
            {
                TryInvokeExactPrPedApi(pr,"SetKeepResistanceAction",target,true,null);return true;
            }
            TryInvokeExactPrPedApi(pr,"SetKeepResistanceAction",target,false,null);
            foreach(Type type in Types(new[]{pr}).Where(t=>t.Name.Equals("PedAPI",StringComparison.OrdinalIgnoreCase)||(t.FullName??"").EndsWith(".PedAPI",StringComparison.OrdinalIgnoreCase)))
            foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name.Equals("SetPedResistanceAction",StringComparison.OrdinalIgnoreCase)).OrderByDescending(m=>m.GetParameters().Length))
            {
                ParameterInfo[] p=method.GetParameters();object[] args=new object[p.Length];bool valid=true;
                for(int i=0;i<p.Length;i++)
                {
                    Type parameterType=p[i].ParameterType;
                    if(parameterType.IsInstanceOfType(target))args[i]=target;
                    else if(parameterType.IsEnum){try{args[i]=Enum.Parse(parameterType,"None",true);}catch{valid=false;break;}}
                    else if(parameterType==typeof(bool))args[i]=true;
                    else if(p[i].HasDefaultValue)args[i]=p[i].DefaultValue;
                    else{valid=false;break;}
                }
                if(!valid)continue;
                try{object result=method.Invoke(null,args);return method.ReturnType!=typeof(bool)||(bool)result;}catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: PR resistance-action update rejected: "+Unwrap(ex).Message);}
            }
            return false;
        }

        private static string GetUnifiedInventory(Assembly cdf,Assembly pr,Entity entity,out string source,out bool available)
        {
            source="";available=false;object record;bool prReturned=false;
            // PR owns the generated search-item list shown by the officer search UI. CDF's
            // GetVehicleData/GetPedData returns a database record, not contraband contents;
            // flattening that record can turn empty schema/category names into false odors.
            if(pr!=null)EnsurePrSearchInventory(pr,entity);
            if(pr!=null&&TryExactInventoryCall(pr,entity,"SearchItemsAPI",entity is Vehicle?"GetVehicleSearchItems":"GetPedSearchItems",out record))
            {
                prReturned=record!=null;string names=ExtractSearchItemNames(record);if(!string.IsNullOrWhiteSpace(names)){available=true;source="PR.SearchItemsAPI";return names;}
                Game.LogTrivial("AdvancedK9 bridge: PR search items are not generated yet; checking strict CDF item names before returning a negative K9 result.");
            }
            // CDF remains the identity/record provider. Only an explicitly named inventory
            // collection is accepted; generic Items and the full record are never scanned.
            if(cdf!=null&&TryExactInventoryCall(cdf,entity,entity is Vehicle?"VehicleDataController":"PedDataController",entity is Vehicle?"GetVehicleData":"GetPedData",out record))
            {
                object items=ReadInstanceMember(record,"SearchItems")??ReadInstanceMember(record,"VehicleSearchItems")??ReadInstanceMember(record,"PedSearchItems")??ReadInstanceMember(record,"InventoryItems")??ReadInstanceMember(record,"Items");
                if(items!=null){available=true;source="CDF strict item-name fields";return ExtractStrictItemNames(items);}
                source="CDF record has no public search-item collection";return "";
            }
            if(prReturned){available=false;source="PR.SearchItemsAPI pending/empty";return "";}
            source=cdf!=null?"CDF inventory API unavailable":pr!=null?"PR inventory API unavailable":"No inventory provider";
            return "";
        }

        private static bool TryExactInventoryCall(Assembly assembly,Entity entity,string typeName,string methodName,out object result)
        {
            result=null;
            foreach(Type type in Types(new[]{assembly}).Where(t=>t.Name.IndexOf(typeName,StringComparison.OrdinalIgnoreCase)>=0||(t.FullName??"").IndexOf(typeName,StringComparison.OrdinalIgnoreCase)>=0))
            foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name.Equals(methodName,StringComparison.OrdinalIgnoreCase)))
            {
                ParameterInfo[] p=method.GetParameters();object argument;if(p.Length!=1||!TryEntityArgument(p[0],entity,out argument))continue;
                try{result=method.Invoke(null,new[]{argument});Game.LogTrivial("AdvancedK9 bridge: inventory reader "+type.FullName+"."+method.Name+" selected.");return true;}catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: inventory reader failed: "+Unwrap(ex).Message);}
            }
            return false;
        }

        private static void EnsurePrSearchInventory(Assembly pr,Entity entity)
        {
            if(pr==null||entity==null||!entity.Exists())return;string key=(entity is Vehicle?"Vehicle:":"Ped:")+entity.Handle;if(!InitializedPrSearchInventories.Add(key))return;
            string subject=entity is Vehicle?"Vehicle":"Ped";
            foreach(Type type in Types(new[]{pr}).Where(t=>t.Name.IndexOf("SearchItemsAPI",StringComparison.OrdinalIgnoreCase)>=0||(t.FullName??"").IndexOf("SearchItemsAPI",StringComparison.OrdinalIgnoreCase)>=0))
            foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>ContainsAny(m.Name,"Generate","Create","Ensure","Initialize","Register","GetOrCreate","Set","Save")&&ContainsAny(m.Name,"Search","Items")))
            {
                ParameterInfo[] p=method.GetParameters();object argument;if(p.Length<1||!TryEntityArgument(p[0],entity,out argument))continue;var args=new object[p.Length];args[0]=argument;bool bind=true;for(int i=1;i<p.Length;i++){if(p[i].HasDefaultValue)args[i]=p[i].DefaultValue;else{bind=false;break;}}if(!bind)continue;
                try{method.Invoke(null,args);Game.LogTrivial("AdvancedK9 bridge: generated and retained "+subject.ToLowerInvariant()+" search inventory once through PR public API "+type.FullName+"."+method.Name+".");return;}catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: PR public inventory initialization failed: "+Unwrap(ex).Message);}
            }
            Game.LogTrivial("AdvancedK9 bridge: no compatible public PR "+subject.ToLowerInvariant()+" inventory initializer was exposed; strict CDF item-name fallback will be used.");
        }

        private static bool TryEntityArgument(ParameterInfo parameter,Entity entity,out object value)
        {
            value=null;Type type=parameter.ParameterType;if(type.IsInstanceOfType(entity)){value=entity;return true;}
            long handle;if(!long.TryParse(entity.Handle.ToString(),out handle))return false;
            if(type==typeof(int)){value=(int)handle;return true;}if(type==typeof(long)){value=handle;return true;}
            return false;
        }

        private static object ReadInstanceMember(object value,string name)
        {
            if(value==null)return null;Type type=value.GetType();
            try{PropertyInfo property=type.GetProperty(name,BindingFlags.Public|BindingFlags.Instance|BindingFlags.IgnoreCase);if(property!=null&&property.CanRead)return property.GetValue(value,null);}catch{}
            try{FieldInfo field=type.GetField(name,BindingFlags.Public|BindingFlags.Instance|BindingFlags.IgnoreCase);if(field!=null)return field.GetValue(value);}catch{}
            return null;
        }

        private static string ExtractSearchItemNames(object value)
        {
            var names=new List<string>();CollectSearchItemNames(value,names,0);return string.Join(" | ",names.Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).Take(40));
        }

        private static string ExtractStrictItemNames(object value)
        {
            var names=new List<string>();CollectStrictItemNames(value,names,0);return string.Join(" | ",names.Where(n=>!string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase).Take(40));
        }

        private static void CollectStrictItemNames(object value,ICollection<string> names,int depth)
        {
            if(value==null||depth>3)return;if(value is IEnumerable enumerable&&!(value is string)){int count=0;foreach(object item in enumerable){if(count++>=40)break;CollectStrictItemNames(item,names,depth+1);}return;}
            foreach(string member in new[]{"ItemName","DisplayName"}){object candidate=ReadInstanceMember(value,member);if(candidate is string&&!string.IsNullOrWhiteSpace((string)candidate)){AddItemName(names,(string)candidate);return;}}
            object nested=ReadInstanceMember(value,"Item");if(nested!=null&&!ReferenceEquals(nested,value))CollectStrictItemNames(nested,names,depth+1);
        }

        private static void CollectSearchItemNames(object value,ICollection<string> names,int depth)
        {
            if(value==null||depth>2)return;if(value is string){AddItemName(names,(string)value);return;}
            if(value is IEnumerable enumerable){int count=0;foreach(object item in enumerable){if(count++>=40)break;CollectSearchItemNames(item,names,depth+1);}return;}
            Type type=value.GetType();
            // PR 1.0.0.5 exposes each generated SearchItem's description in the
            // public Value field. Keep the aliases for compatible PR releases.
            bool found=false;foreach(string member in new[]{"Value","ItemName","DisplayName","Name","Label","Text"})
            {
                object candidate=ReadInstanceMember(value,member);if(candidate is string&&!string.IsNullOrWhiteSpace((string)candidate)){AddItemName(names,(string)candidate);found=true;break;}
            }
            // Preserve PR's structured odor metadata as well as its display text.
            // This identifies "burnt spoon" (Heroin) and "blotter paper" (LSD)
            // without guessing solely from their presentation wording.
            foreach(string member in new[]{"DrugType","FirearmType","WeaponType","ExplosiveType","ItemType","Category"})
            {
                object candidate=ReadInstanceMember(value,member);if(candidate!=null)AddItemName(names,Convert.ToString(candidate));
            }
            if(ContainsAny(type.Name,"Drug","Firearm","Weapon","Explosive"))AddItemName(names,type.Name);
            if(!found){object nested=ReadInstanceMember(value,"Item");if(nested!=null&&!ReferenceEquals(nested,value))CollectSearchItemNames(nested,names,depth+1);}
        }

        private static void AddItemName(ICollection<string> names,string value)
        {
            value=(value??"").Trim();if(value.Length>0&&value.Length<=160)names.Add(value);
        }

        private static void ProcessK9Indication(IDictionary<string,string> request,Assembly nexus,Assembly pr,Entity target)
        {
            if(!Read(request,"Action").Equals("K9Indication",StringComparison.OrdinalIgnoreCase))return;
            string id=Read(request,"RequestId");if(string.IsNullOrWhiteSpace(id)||id==_lastActionRequestId)return;
            _lastActionRequestId=_actionRequestId=id;_actionSucceeded=false;_actionSink="Local AdvancedK9 log";
            bool positive;bool.TryParse(Read(request,"Positive"),out positive);
            string specialty=Read(request,"Specialty"),k9=Read(request,"K9Name"),targetLabel=Read(request,"TargetLabel");
            if(string.IsNullOrWhiteSpace(k9))k9="K9";if(string.IsNullOrWhiteSpace(specialty))specialty="General";if(string.IsNullOrWhiteSpace(targetLabel))targetLabel=target is Vehicle?"vehicle":"person";
            string result=positive?"POSITIVE "+specialty.ToUpperInvariant()+" indication":"NEGATIVE indication";
            string narrative="AdvancedK9: K9 "+k9+" completed a "+targetLabel+" sniff — "+result+". Inventory remains undisclosed pending officer search.";
            _actionDetail=narrative;
            if(target!=null&&target.Exists()&&pr!=null)QueueOfficerSearchReconciliation(pr,target,positive,specialty,k9);
            if(ReadBool(request,"ShareWithNexusMDT",true)&&nexus!=null&&TryAppendNexusIncidentNote(nexus,narrative,out _actionSink))_actionSucceeded=true;
            else if(pr!=null&&TryNamedWriter(pr,new[]{"RecordK9Indication","SetK9Indication","AddK9Indication","SetK9Alert","RecordCanineAlert"},target,positive,specialty,k9,id,narrative,out _actionSink))_actionSucceeded=true;
            Game.LogTrivial("AdvancedK9 bridge: K9 indication "+(_actionSucceeded?"published to "+_actionSink:"retained locally; no compatible public NexusMDT/PR writer")+". "+narrative);
        }

        private static void QueueOfficerSearchReconciliation(Assembly pr,Entity target,bool positive,string specialty,string k9)
        {
            string source;bool available;string items=GetUnifiedInventory(null,pr,target,out source,out available);if(!available)return;
            string key=(target is Vehicle?"Vehicle:":"Ped:")+target.Handle;
            PendingOfficerSearches[key]=new PendingOfficerSearch{Target=target,TargetType=target is Vehicle?"vehicle":"person",Items=items,Positive=positive,Specialty=specialty,K9Name=k9,ExpiresUtc=DateTime.UtcNow.AddMinutes(15)};
        }

        private static void ProcessPendingOfficerSearches(Assembly pr,Assembly nexus)
        {
            if(PendingOfficerSearches.Count==0||DateTime.UtcNow<_nextOfficerSearchReconciliationUtc)return;_nextOfficerSearchReconciliationUtc=DateTime.UtcNow.AddSeconds(2);
            foreach(string key in PendingOfficerSearches.Keys.ToArray())
            {
                PendingOfficerSearch pending=PendingOfficerSearches[key];if(DateTime.UtcNow>pending.ExpiresUtc){PendingOfficerSearches.Remove(key);continue;}
                if(!pending.SearchCompleted&&pending.Target!=null&&pending.Target.Exists())pending.SearchCompleted=HasOfficerSearched(pr,pending.Target);
                if(!pending.SearchCompleted||nexus==null)continue;
                if(pending.Target!=null&&pending.Target.Exists()){string refreshedSource;bool refreshedAvailable;string refreshed=GetUnifiedInventory(null,pr,pending.Target,out refreshedSource,out refreshedAvailable);if(refreshedAvailable)pending.Items=refreshed;}
                string itemSummary=string.IsNullOrWhiteSpace(pending.Items)?"No items found.":"Items found: "+pending.Items+".";
                string match=pending.Positive?" Prior K9 indication: positive "+pending.Specialty.ToLowerInvariant()+".":" Prior K9 indication: negative.";
                string sink;if(TryAppendNexusIncidentNote(nexus,"AdvancedK9 officer "+pending.TargetType+" search — "+itemSummary+match,out sink))
                {
                    Game.LogTrivial("AdvancedK9 bridge: reconciled officer search with "+sink+" ("+(string.IsNullOrWhiteSpace(pending.Items)?0:pending.Items.Split('|').Length)+" item entries).");PendingOfficerSearches.Remove(key);
                }
            }
        }

        private static bool HasOfficerSearched(Assembly pr,Entity target)
        {
            if(pr==null)return false;string methodName=target is Vehicle?"GetHasVehicleBeenSearched":"GetHasPedBeenSearched";
            foreach(Type type in Types(new[]{pr}))foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name.Equals(methodName,StringComparison.OrdinalIgnoreCase)&&m.ReturnType==typeof(bool)))
            {
                ParameterInfo[] p=method.GetParameters();object argument;if(p.Length!=1||!TryEntityArgument(p[0],target,out argument))continue;
                try{return (bool)method.Invoke(null,new[]{argument});}catch{}
            }
            return false;
        }

        private static readonly BiteReportJournal BiteReports=new BiteReportJournal(Path.Combine(DirectoryPath,"BiteMdtOutbox"));
        private static DateTime _nextBiteReportPump=DateTime.MinValue;
        private static void BiteReportStatus(string episode,string status)
        {
            if(BiteReports.Status(episode)==status)return;
            BiteReports.Status(episode,status);Game.LogTrivial("AdvancedK9 MDT episode "+episode+": "+status);
        }
        private static string PersonaName(Ped ped)
        {
            if(ped==null||!ped.Exists())return "";
            foreach(var method in typeof(Functions).GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>m.Name=="GetPersonaForPed"))
            {
                var p=method.GetParameters();if(p.Length!=1||!p[0].ParameterType.IsInstanceOfType(ped))continue;
                try{object persona=method.Invoke(null,new object[]{ped});return Convert.ToString(ReadInstanceMember(persona,"FullName"));}catch{}
            }
            return "";
        }
        private static void ProcessBiteMdtReports(Assembly nexus)
        {
            if(DateTime.UtcNow<_nextBiteReportPump)return;_nextBiteReportPump=DateTime.UtcNow.AddSeconds(2);
            try
            {
                if(!BiteReports.Enabled)return;
                var pending=BiteReports.Events(true).GroupBy(e=>e.Episode);
                int writes=0;
                foreach(var group in pending)
                {
                    string episode=group.Key;
                    if(!BiteReports.Seen(episode))
                    {
                        var bite=BiteReports.Events().FirstOrDefault(e=>e.Episode==episode&&e.Stage=="Bite");
                        // Only link automatically at the bite itself. A later active
                        // report must never receive an older, unbound patient's notes.
                        if(bite!=null&&DateTime.UtcNow-bite.Utc<TimeSpan.FromSeconds(10)&&nexus!=null)
                        {
                            string active=ResolveNexusIncidentNumber(nexus);
                            if(BiteReportJournal.ValidReport(active))BiteReports.Bind(episode,active);
                        }
                        if(bite!=null)
                        {
                            var patient=World.GetAllPeds().FirstOrDefault(p=>p!=null&&p.Exists()&&p.Handle.ToString()==bite.PedHandle&&string.Equals(p.Model.Name,bite.Model,StringComparison.OrdinalIgnoreCase));
                            string name=DateTime.UtcNow-bite.Utc<TimeSpan.FromSeconds(10)?PersonaName(patient):"";
                            string officer=DateTime.UtcNow-bite.Utc<TimeSpan.FromSeconds(10)?PersonaName(Game.LocalPlayer.Character):"";
                            BiteReports.SaveSubject(episode,"Patient: "+(string.IsNullOrWhiteSpace(name)?"identity unavailable at capture":name)+". Handler: "+(string.IsNullOrWhiteSpace(officer)?"player handler":officer)+".");
                        }
                        BiteReports.MarkSeen(episode);
                    }
                    string report=BiteReports.Report(episode);
                    if(string.IsNullOrWhiteSpace(report))
                    {BiteReportStatus(episode,"Pending: link this bite to its Nexus incident number in K9 Profile > Bite / EMS MDT reports.");continue;}
                    if(nexus==null){BiteReportStatus(episode,"Pending: NexusMDT is not loaded.");continue;}
                    Type type=nexus.GetType("NexusMDT.Api.DispatchBridge",false);
                    MethodInfo writer=type==null?null:type.GetMethods(BindingFlags.Public|BindingFlags.Static).FirstOrDefault(m=>m.Name=="AppendIncidentNote"&&m.GetParameters().Length==2&&m.GetParameters().All(p=>p.ParameterType==typeof(string))&&(m.ReturnType==typeof(void)||m.ReturnType==typeof(bool)));
                    if(writer==null){BiteReportStatus(episode,"Pending: supported Nexus AppendIncidentNote API unavailable.");continue;}
                    foreach(var e in group.OrderBy(e=>e.Utc).ThenBy(e=>Array.IndexOf(BiteReportJournal.Stages,e.Stage)))
                    {
                        if(BiteReportJournal.Uncertain(e))
                        {BiteReportStatus(episode,"Delivery uncertain: check the MDT incident before retrying unconfirmed notes.");break;}
                        if(writes>=4)return;
                        string note="[AdvancedK9 "+episode+"/"+e.Stage+"] "+e.Utc.ToString("u")+" | K9 "+e.K9+" | "+BiteReports.Subject(episode)+" "+e.Detail+" Location: "+e.Position+".";
                        if(!BiteReportJournal.BeginDelivery(e))continue;
                        try
                        {
                            writes++;object result=writer.Invoke(null,new object[]{report,note});
                            if(writer.ReturnType==typeof(bool)&&!(bool)result)
                            {BiteReportJournal.Reject(e);BiteReportStatus(episode,"Pending: Nexus rejected the incident note; verify the linked incident number.");break;}
                            BiteReportJournal.Accept(e,report);
                            BiteReportStatus(episode,"Nexus note writer accepted "+e.Stage+" for incident "+report+". Verify the MDT report narrative.");
                            Game.LogTrivial("AdvancedK9 MDT: API accepted event "+episode+"/"+e.Stage+" into incident "+report+"; final report persistence is owned by NexusMDT.");
                        }
                        catch(Exception ex)
                        {BiteReportStatus(episode,"Delivery uncertain: "+Unwrap(ex).GetType().Name+". Check MDT before retrying; automatic duplicate retry blocked.");break;}
                    }
                }
            }
            catch(Exception ex){Game.LogTrivial("AdvancedK9 MDT report pump contained: "+ex.Message);}
        }

        private static bool TryAppendNexusIncidentNote(Assembly nexus,string narrative,out string sink)
        {
            sink="";string number=ResolveNexusIncidentNumber(nexus);if(string.IsNullOrWhiteSpace(number)){sink="NexusMDT active report unavailable";return false;}
            foreach(Type type in Types(new[]{nexus}).Where(t=>(t.FullName??"").IndexOf("NexusMDT.Api",StringComparison.OrdinalIgnoreCase)>=0||t.Name.Equals("DispatchBridge",StringComparison.OrdinalIgnoreCase)))
            foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance).Where(m=>m.Name.Equals("AppendIncidentNote",StringComparison.OrdinalIgnoreCase)))
            {
                object instance=null;if(!method.IsStatic&&!TryGetPublicSingleton(type,out instance))continue;ParameterInfo[] p=method.GetParameters();if(p.Length!=2||p.Any(x=>x.ParameterType!=typeof(string)))continue;
                object[] args=new object[2];for(int i=0;i<2;i++)args[i]=(p[i].Name??"").IndexOf("number",StringComparison.OrdinalIgnoreCase)>=0?number:narrative;
                try{method.Invoke(instance,args);sink=type.FullName+"."+method.Name+" report "+number;return true;}catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: Nexus incident-note writer failed: "+Unwrap(ex).Message);}
            }
            sink="NexusMDT public AppendIncidentNote unavailable";return false;
        }

        private static string ResolveNexusIncidentNumber(Assembly nexus)
        {
            if(nexus==null)return "";string[] names={"GetCurrentIncidentNumber","GetActiveIncidentNumber","GetCurrentReportNumber","GetActiveReportNumber","GetCurrentCallNumber","GetActiveCallNumber","CurrentIncidentNumber","ActiveIncidentNumber","CurrentReportNumber","ActiveReportNumber","CurrentCallNumber","ActiveCallNumber"};
            foreach(Type type in Types(new[]{nexus}).Where(t=>(t.FullName??"").IndexOf("NexusMDT.Api",StringComparison.OrdinalIgnoreCase)>=0||t.Name.Equals("DispatchBridge",StringComparison.OrdinalIgnoreCase)||t.Name.Equals("NexusApi",StringComparison.OrdinalIgnoreCase)))
            {
                foreach(PropertyInfo property in type.GetProperties(BindingFlags.Public|BindingFlags.Static).Where(p=>names.Any(n=>p.Name.Equals(n,StringComparison.OrdinalIgnoreCase))&&p.PropertyType==typeof(string)))try{string value=property.GetValue(null,null) as string;if(IsPlausibleIncidentNumber(value))return value;}catch{}
                foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>names.Any(n=>m.Name.Equals(n,StringComparison.OrdinalIgnoreCase))&&m.ReturnType==typeof(string)&&m.GetParameters().Length==0))try{string value=method.Invoke(null,null) as string;if(IsPlausibleIncidentNumber(value))return value;}catch{}
                foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static).Where(m=>new[]{"GetCurrentIncident","GetActiveIncident","GetCurrentCall","GetActiveCall"}.Contains(m.Name)&&m.GetParameters().Length==0&&m.ReturnType!=typeof(void)))try{string value=ReadNumberFromObject(method.Invoke(null,null));if(IsPlausibleIncidentNumber(value))return value;}catch{}
                foreach(PropertyInfo property in type.GetProperties(BindingFlags.Public|BindingFlags.Static).Where(p=>p.GetIndexParameters().Length==0&&ContainsAny(p.Name,"CurrentCall","ActiveCall","CurrentIncident","ActiveIncident")))try{string value=ReadNumberFromObject(property.GetValue(null,null));if(IsPlausibleIncidentNumber(value))return value;}catch{}
            }
            return "";
        }

        private static string ReadNumberFromObject(object value)
        {
            if(value==null)return "";if(value is string)return (string)value;foreach(string name in new[]{"Number","ReportNumber","IncidentNumber","CallNumber"}){object candidate=ReadInstanceMember(value,name);if(candidate!=null)return Convert.ToString(candidate);}return "";
        }

        private static bool IsPlausibleIncidentNumber(string value)=>BiteReportJournal.ValidReport(value)&&!new[]{"none","null","unknown","unavailable"}.Contains(value.ToLowerInvariant())&&value.IndexOf("AdvancedK9",StringComparison.OrdinalIgnoreCase)<0;

        private static bool TryNamedWriter(Assembly assembly,IEnumerable<string> names,Entity target,bool positive,string specialty,string k9,string id,string narrative,out string sink)
        {
            sink="";
            foreach(Type type in Types(new[]{assembly}).OrderByDescending(t=>(t.FullName??"").IndexOf("NexusApi",StringComparison.OrdinalIgnoreCase)>=0))
            foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance).Where(m=>names.Any(n=>m.Name.Equals(n,StringComparison.OrdinalIgnoreCase))))
            {
                object instance=null;if(!method.IsStatic&&!TryGetPublicSingleton(type,out instance))continue;
                object[] args;if(!TryBindWriter(method,target,positive,specialty,k9,id,narrative,out args))continue;
                try{method.Invoke(instance,args);sink=type.FullName+"."+method.Name;return true;}catch(Exception ex){Game.LogTrivial("AdvancedK9 bridge: writer "+type.FullName+"."+method.Name+" rejected request: "+Unwrap(ex).Message);}
            }
            return false;
        }

        private static bool TryBindWriter(MethodInfo method,Entity target,bool positive,string specialty,string k9,string id,string narrative,out object[] args)
        {
            ParameterInfo[] p=method.GetParameters();args=new object[p.Length];bool meaningful=false;
            for(int i=0;i<p.Length;i++)
            {
                Type type=p[i].ParameterType;string name=(p[i].Name??"").ToLowerInvariant();
                if(target!=null&&type.IsInstanceOfType(target)){args[i]=target;meaningful=true;}
                else if(type==typeof(string))
                {
                    if(ContainsAny(name,"specialty","category","result","alerttype"))args[i]=specialty;
                    else if(ContainsAny(name,"dog","k9name"))args[i]=k9;
                    else if(ContainsAny(name,"request","correlation","eventid"))args[i]=id;
                    else if(ContainsAny(name,"source","plugin","origin"))args[i]="AdvancedK9";
                    else args[i]=narrative;
                    meaningful=true;
                }
                else if(type==typeof(bool)){args[i]=positive;meaningful=true;}
                else if(type==typeof(DateTime)){args[i]=DateTime.UtcNow;}
                else if(type.IsEnum){try{args[i]=Enum.Parse(type,specialty,true);}catch{args[i]=Enum.GetValues(type).GetValue(0);}}
                else if((type==typeof(int)||type==typeof(long))&&ContainsAny(name,"handle","entity","ped","vehicle")){long handle;long.TryParse(target==null?"0":target.Handle.ToString(),out handle);args[i]=type==typeof(int)?(object)(int)handle:handle;meaningful=true;}
                else if(p[i].HasDefaultValue)args[i]=p[i].DefaultValue;
                else return false;
            }
            return meaningful;
        }

        private static bool TryGetPublicSingleton(Type type,out object value)
        {
            value=null;foreach(string name in new[]{"Instance","Current"})try{PropertyInfo p=type.GetProperty(name,BindingFlags.Public|BindingFlags.Static);if(p!=null&&type.IsAssignableFrom(p.PropertyType)){value=p.GetValue(null,null);if(value!=null)return true;}}catch{}
            return false;
        }

        private static void LogIntegrationSurfaces(Assembly cdf,Assembly pr,Assembly nexus)
        {
            if(nexus!=null)foreach(Type type in Types(new[]{nexus}).Where(t=>(t.FullName??"").StartsWith("NexusMDT.Api.",StringComparison.Ordinal)))
            {
                foreach(var member in type.GetMembers(BindingFlags.Public|BindingFlags.Static).Where(m=>ContainsAny(m.Name,"Incident","CurrentCall","ActiveCall","Report","Dismiss","Code4")))
                    Game.LogTrivial("AdvancedK9 MDT public integration surface: "+type.FullName+"."+member+".");
            }
            Game.LogTrivial("AdvancedK9 bridge inventory integration: CDF="+(cdf!=null)+", PR="+(pr!=null)+", NexusMDT="+(nexus!=null)+"; AdvancedK9 never modifies third-party inventory files or records.");
            foreach(Assembly assembly in new[]{cdf,pr,nexus}.Where(a=>a!=null))foreach(Type type in Types(new[]{assembly}))foreach(MethodInfo method in type.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.Instance).Where(m=>ContainsAny(m.Name,"GetPedData","GetVehicleData","GetPedSearchItems","GetVehicleSearchItems","AppendIncidentNote","CaptureSearch","RecordK9Indication","IsPedArrested","IsPedCuffed","SetPedAsStopped","SetInterceptPedAnyArrest","SetPedResistanceChance","SetPedSurrenderChance","SetPedResistanceAction","Custody","RequestPoliceTransport","RequestPrisonerTransport","DispatchNarrat","SpeakIncident","DispatchEvent")))Game.LogTrivial("AdvancedK9 bridge API surface: "+type.FullName+"."+method.Name+"("+string.Join(",",method.GetParameters().Select(p=>p.ParameterType.Name+" "+p.Name))+ ").");
        }

        private sealed class PendingOfficerSearch
        {
            public Entity Target;public string TargetType,Items,Specialty,K9Name;public bool Positive,SearchCompleted;public DateTime ExpiresUtc;
        }

        private static T FindEntity<T>(IEnumerable<Assembly> assemblies,IEnumerable<string> names) where T:Entity
        {
            foreach(Type type in Types(assemblies))
            {
                foreach(PropertyInfo property in Properties(type).Where(p=>names.Any(n=>p.Name.Equals(n,StringComparison.OrdinalIgnoreCase))&&typeof(T).IsAssignableFrom(p.PropertyType)))
                    try{var value=property.GetValue(null,null) as T;if(value!=null&&value.Exists())return value;}catch{}
                foreach(MethodInfo method in Methods(type).Where(m=>names.Any(n=>m.Name.Equals(n,StringComparison.OrdinalIgnoreCase))&&typeof(T).IsAssignableFrom(m.ReturnType)&&m.GetParameters().Length==0))
                    try{var value=method.Invoke(null,null) as T;if(value!=null&&value.Exists())return value;}catch{}
            }
            return null;
        }

        private static object GetRecord(IEnumerable<Assembly> assemblies,Entity entity)
        {
            if(entity==null||!entity.Exists())return null;
            foreach(Type type in Types(assemblies))foreach(MethodInfo method in Methods(type).Where(m=>m.Name.IndexOf("Get",StringComparison.OrdinalIgnoreCase)>=0&&ContainsAny(m.Name,"Data","Record","Inventory","Items")))
            {
                ParameterInfo[] p=method.GetParameters();if(p.Length!=1||!p[0].ParameterType.IsInstanceOfType(entity))continue;
                try{object value=method.Invoke(null,new object[]{entity});if(value!=null)return value;}catch{}
            }
            return null;
        }

        private static IEnumerable<Type> Types(IEnumerable<Assembly> assemblies){foreach(Assembly assembly in assemblies){Type[] types;string key=assembly.FullName??assembly.GetName().Name;if(!TypeCache.TryGetValue(key,out types)){try{types=assembly.GetTypes();}catch(ReflectionTypeLoadException ex){types=ex.Types.Where(t=>t!=null).ToArray();}catch{continue;}TypeCache[key]=types;}foreach(Type type in types)yield return type;}}
        private static IEnumerable<MethodInfo> Methods(Type type){try{return type.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static);}catch{return Array.Empty<MethodInfo>();}}
        private static IEnumerable<PropertyInfo> Properties(Type type){try{return type.GetProperties(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static);}catch{return Array.Empty<PropertyInfo>();}}
        private static Assembly Find(params string[] names)=>AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>names.Any(n=>a.GetName().Name.IndexOf(n,StringComparison.OrdinalIgnoreCase)>=0));
        private static string VersionOf(Assembly assembly)=>assembly==null?"":assembly.GetName().Name+" "+assembly.GetName().Version;
        private static string HandleOf(Entity entity)=>entity!=null&&entity.Exists()?entity.Handle.ToString():"";
        private static string Encode(string value)=>Convert.ToBase64String(Encoding.UTF8.GetBytes(value??""));
        private static string Read(IDictionary<string,string> map,string key){string value;return map!=null&&map.TryGetValue(key,out value)?value:"";}
        private static bool ReadBool(IDictionary<string,string> map,string key,bool fallback){bool value;string text=Read(map,key);return string.IsNullOrWhiteSpace(text)?fallback:bool.TryParse(text,out value)?value:fallback;}
        private static Exception Unwrap(Exception ex)=>ex is TargetInvocationException&&ex.InnerException!=null?ex.InnerException:ex;
        private static bool ContainsAny(string value,params string[] terms)=>terms.Any(t=>value.IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0);
        private static string Flatten(object value,int depth,HashSet<object> visited){if(value==null||depth>3)return "";Type type=value.GetType();if(type.IsPrimitive||value is string||value is decimal||type.IsEnum)return Convert.ToString(value);if(!type.IsValueType&&!visited.Add(value))return "";var sb=new StringBuilder();if(value is IEnumerable enumerable){int count=0;foreach(object item in enumerable){if(count++>=40)break;sb.Append(' ').Append(Flatten(item,depth+1,visited));}return sb.ToString();}foreach(PropertyInfo property in type.GetProperties(BindingFlags.Public|BindingFlags.Instance).Where(p=>p.CanRead&&p.GetIndexParameters().Length==0).Take(40)){try{sb.Append(' ').Append(property.Name).Append('=').Append(Flatten(property.GetValue(value,null),depth+1,visited));}catch{}}return sb.ToString();}
        private sealed class ReferenceComparer:IEqualityComparer<object>{public static readonly ReferenceComparer Instance=new ReferenceComparer();public new bool Equals(object x,object y)=>ReferenceEquals(x,y);public int GetHashCode(object obj)=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);}
    }
}


