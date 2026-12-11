using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AdvancedK9.Medical;
using AdvancedK9.Runtime;
using Rage;
namespace AdvancedK9.LSPDFRBridge
{
 public sealed partial class EntryPoint
 {
  private static readonly Dictionary<string,string> PatientCustodyIds=new Dictionary<string,string>();
  private static void ProcessPatientCustodyRequests(Assembly pr)
  {
   string root=Path.Combine("Plugins","LSPDFR","AdvancedK9","K9Custody");
   if(!Directory.Exists(root))return;
   foreach(string file in Directory.GetFiles(root,"*.request"))
   {
    try
    {
     var data=MedicalHandoffProtocol.Read(file);
     if(!MedicalHandoffProtocol.Fresh(data,DateTime.UtcNow))continue;
     string id=MedicalHandoffProtocol.Value(data,"RequestId"),previous;
     if(!Guid.TryParseExact(id,"N",out _)||(PatientCustodyIds.TryGetValue(file,out previous)&&previous==id))continue;
     int handle;uint model;long address;
     if(!int.TryParse(MedicalHandoffProtocol.Value(data,"Handle"),out handle)||!uint.TryParse(MedicalHandoffProtocol.Value(data,"Model"),out model)||
        !long.TryParse(MedicalHandoffProtocol.Value(data,"Address"),out address)||handle<=0||address==0)continue;
     var identity=new PedIdentity{Handle=handle,Model=model,Address=address};
     if(Path.GetFileNameWithoutExtension(file)!=MedicalHandoffProtocol.Key(handle,model,address))continue;
     var patient=World.GetAllPeds().FirstOrDefault(p=>identity.Matches(p));
     PatientCustodyIds[file]=id;
     if(patient!=null)ProcessK9CustodyControl(data,pr,patient);
    }
    catch(Exception ex){Game.LogTrivial("AdvancedK9 patient custody channel: "+ex.GetType().Name+": "+ex.Message);}
   }
  }
 }
}
