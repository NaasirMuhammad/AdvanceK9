using System;
using System.Collections.Generic;
using AdvancedK9.Medical;

public sealed class Patient { public bool Pursued=true; }
public static class PerPedApi
{
 public static int Calls,WrongOverload,WholePursuit;
 public static bool IsPedInPursuit(Patient p)=>p.Pursued;
 public static void RemovePedFromPursuit(Patient p){Calls++;p.Pursued=false;}
 public static void RemovePedFromPursuit(int pursuit,Patient p){WrongOverload++;}
 public static void ForceEndPursuit(int pursuit){WholePursuit++;}
}
public static class NoVerifierApi
{
 public static int Calls;
 public static object GetActivePursuit()=>null;
 public static void RemovePedFromPursuit(Patient p){Calls++;p.Pursued=false;}
}
public static class WrongApi { public static void RemovePedFromPursuit(int pursuit,Patient p){} }
static class MedicalPursuitTests
{
 static void Check(bool v,string why){if(!v)throw new Exception(why);}
 static void Main()
 {
  var patient=new Patient();var other=new Patient();bool applied=false;string detail;
  Check(MedicalPursuitApi.Remove(typeof(PerPedApi),typeof(Patient),patient,()=>true,ref applied,out detail),"Exact public per-ped API must remove patient.");
  Check(PerPedApi.Calls==1&&PerPedApi.WrongOverload==0&&PerPedApi.WholePursuit==0&&other.Pursued,"Other suspects and whole pursuit must remain untouched.");
  MedicalPursuitApi.Remove(typeof(PerPedApi),typeof(Patient),patient,()=>true,ref applied,out detail);
  Check(PerPedApi.Calls==1,"A verified clear patient must not be removed twice.");
  patient.Pursued=true;
  Check(MedicalPursuitApi.Remove(typeof(PerPedApi),typeof(Patient),patient,()=>true,ref applied,out detail)&&PerPedApi.Calls==2,"A patient re-added to pursuit must be removed again.");
  patient.Pursued=true;
  Check(!MedicalPursuitApi.Remove(typeof(PerPedApi),typeof(Patient),patient,()=>false,ref applied,out detail)&&PerPedApi.Calls==2,"A stale identity cannot invoke native-backed removal.");
  applied=false;
  Check(MedicalPursuitApi.Remove(typeof(NoVerifierApi),typeof(Patient),patient,()=>true,ref applied,out detail)&&NoVerifierApi.Calls==1,"Absence of a player pursuit must not bypass targeted removal.");
  MedicalPursuitApi.Remove(typeof(NoVerifierApi),typeof(Patient),patient,()=>true,ref applied,out detail);
  Check(NoVerifierApi.Calls==1&&detail.Contains("verification"),"Without a verifier, retain applied status honestly and avoid repeated unverified calls.");
  applied=false;
  Check(!MedicalPursuitApi.Remove(typeof(WrongApi),typeof(Patient),patient,()=>true,ref applied,out detail),"The wrong overload must never be treated as successful.");
  var data=new Dictionary<string,string>{{"UtcTicks",DateTime.UtcNow.AddSeconds(-16).Ticks.ToString()}};
  Check(!MedicalHandoffProtocol.Fresh(data,DateTime.UtcNow),"Stale medical requests must expire.");
  data["UtcTicks"]=DateTime.UtcNow.Ticks.ToString();Check(MedicalHandoffProtocol.Fresh(data,DateTime.UtcNow),"Live requests must be accepted.");
  data["UtcTicks"]=long.MaxValue.ToString();Check(!MedicalHandoffProtocol.Fresh(data,DateTime.UtcNow),"Invalid tick values must not escape parsing.");
  Check(MedicalHandoffProtocol.Key(12,13,14)!=MedicalHandoffProtocol.Key(12,13,15),"A reused entity handle must use a new identity-specific channel.");
  var pending=new BitePatientQueue<Patient>();
  Check(pending.Enqueue(patient)&&pending.Enqueue(other)&&!pending.Enqueue(patient)&&pending.Count==2,"One medical request must queue different patients once each.");
  Check(pending.Dequeue()==patient&&pending.Count==1,"Starting care for the first patient must preserve the second.");
  Check(pending.Dequeue()==other&&pending.Count==0,"The next patient must be served independently.");
  pending.Enqueue(patient);pending.Clear();Check(pending.Count==0&&pending.Enqueue(patient),"Shutdown must reset queued identities.");
  Console.WriteLine("Targeted EMS pursuit removal, re-entry, identity and request-expiry regressions passed.");
 }
}
