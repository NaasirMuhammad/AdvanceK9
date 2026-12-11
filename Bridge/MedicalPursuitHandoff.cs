using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AdvancedK9.Medical;
using AdvancedK9.Runtime;
using Rage;

namespace AdvancedK9.LSPDFRBridge
{
    public sealed partial class EntryPoint
    {
        private sealed class MedicalRemoval
        {
            internal PedIdentity Identity;
            internal bool Applied,Accepted;
            internal string RequestId="",Detail="";
            internal DateTime Seen;
        }
        private static readonly Dictionary<string,MedicalRemoval> MedicalRemovals=new Dictionary<string,MedicalRemoval>();
        private static bool MedicalOwnsIdentity(PedIdentity identity)
        {
            MedicalRemoval state;
            return MedicalRemovals.TryGetValue(MedicalHandoffProtocol.Key(identity.Handle,identity.Model,identity.Address),out state)&&
                state.Accepted&&(DateTime.UtcNow-state.Seen).TotalSeconds<=20;
        }
        private static void ProcessMedicalPursuitHandoffs()
        {
            if(!Directory.Exists(MedicalHandoffProtocol.DirectoryPath))return;
            foreach(string file in Directory.GetFiles(MedicalHandoffProtocol.DirectoryPath,"*.request"))
            {
                try
                {
                    var data=MedicalHandoffProtocol.Read(file);
                    if(!MedicalHandoffProtocol.Fresh(data,DateTime.UtcNow))continue;
                    string id=MedicalHandoffProtocol.Value(data,"RequestId");
                    if(!Guid.TryParseExact(id,"N",out _))continue;
                    int handle;uint model;long address;
                    if(!int.TryParse(MedicalHandoffProtocol.Value(data,"Handle"),out handle)||
                       !uint.TryParse(MedicalHandoffProtocol.Value(data,"Model"),out model)||
                       !long.TryParse(MedicalHandoffProtocol.Value(data,"Address"),out address)||handle<=0||address==0)continue;
                    string key=MedicalHandoffProtocol.Key(handle,model,address);
                    if(Path.GetFileNameWithoutExtension(file)!=key)continue;
                    MedicalRemoval state;
                    if(!MedicalRemovals.TryGetValue(key,out state))
                        MedicalRemovals[key]=state=new MedicalRemoval{Identity=new PedIdentity{Handle=handle,Model=model,Address=address}};
                    state.Seen=DateTime.UtcNow;
                    if(state.RequestId==id)continue;
                    var patient=World.GetAllPeds().FirstOrDefault(p=>state.Identity.Matches(p));
                    state.RequestId=id;
                    if(patient!=null)
                    {
                        state.Accepted=true;
                        K9PhysicalCustody hold;
                        if(K9PhysicalHolds.TryGetValue(patient.Handle,out hold))
                        {
                            RestoreK9PhysicalCustody(Find("PolicingRedefined","Policing Redefined"),hold,true,true);
                            K9PhysicalHolds.Remove(patient.Handle);
                        }
                    }
                    string previous=state.Detail;
                    string detail;
                    bool success=patient!=null&&MedicalPursuitApi.Remove(typeof(LSPD_First_Response.Mod.API.Functions),typeof(Ped),patient,
                        ()=>state.Identity.Matches(patient)&&!patient.IsDead,ref state.Applied,out state.Detail);
                    detail=patient==null?"Patient unavailable; no pursuit mutation performed.":state.Detail;
                    MedicalHandoffProtocol.Write(Path.ChangeExtension(file,"state"),new[]{"RequestId="+id,"Succeeded="+success,
                        "Detail="+detail.Replace("\r"," ").Replace("\n"," "),"UtcTicks="+DateTime.UtcNow.Ticks});
                    if(previous!=detail||!success)
                        Game.LogTrivial("AdvancedK9 EMS dedicated pursuit handoff: ped="+handle+", success="+success+"; "+detail);
                }
                catch(Exception ex){Game.LogTrivial("AdvancedK9 EMS dedicated handoff contained: "+ex.GetType().Name+": "+ex.Message);}
            }
            foreach(var key in MedicalRemovals.Where(p=>(DateTime.UtcNow-p.Value.Seen).TotalSeconds>20).Select(p=>p.Key).ToArray())MedicalRemovals.Remove(key);
        }
    }
}
