using System;
using AdvancedK9.Medical;

static class EmsDepartureTests
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);}
    static void Main()
    {
        Check(EmsDeparturePolicy.NeedsHospital(true,100,99,0),"A failed transport must not lose hospital need on reassessment.");
        Check(EmsDeparturePolicy.NeedsHospital(false,59,99,0),"Critical health requires hospital regardless of optional transport chance.");
        Check(!EmsDeparturePolicy.NeedsHospital(false,75,99,30),"Ordinary on-scene clearance remains available.");
        Check(EmsDeparturePolicy.NeedsHospital(false,75,0,30),"Configured transport assignment remains available.");
        Check(!EmsDeparturePolicy.CanDepart(true,true,false,true,true),"Driver must wait for available partner to board.");
        Check(!EmsDeparturePolicy.CanDepart(true,true,true,true,false),"Crew cannot depart without hospital patient.");
        Check(!EmsDeparturePolicy.CanDepart(false,true,true,false,true),"Wrong/missing driver seat cannot pass boarding.");
        Check(EmsDeparturePolicy.CanDepart(true,true,true,true,true),"Loaded hospital crew can depart.");
        Check(EmsDeparturePolicy.CanDepart(true,false,false,false,false),"A missing partner must not strand an empty ambulance with a valid driver.");
        Check(EmsDeparturePolicy.RetainStretcher(false,true,true,false,true,true),"A delayed pursuit handoff must retain the secured patient and equipment.");
        Check(!EmsDeparturePolicy.RetainStretcher(true,true,true,false,true,true),"A loaded patient releases the stretcher.");
        Check(!EmsDeparturePolicy.RetainStretcher(false,true,true,true,true,true),"Cancellation must release the stretcher attachment.");
        Check(!EmsDeparturePolicy.RetainStretcher(false,true,false,false,true,true),"Shutdown must release the stretcher attachment.");
        Check(!EmsDeparturePolicy.RetainStretcher(false,false,true,false,true,true),"An unsecured patient cannot be retained as loaded.");
        Check(!EmsDeparturePolicy.RetainStretcher(false,true,true,false,true,false),"Missing equipment cannot retain an attachment.");
        Check(EmsDeparturePolicy.ReuseSceneCrew(true,false,true,true),"A crew must treat the next waiting patient without dispatching another ambulance.");
        Check(!EmsDeparturePolicy.ReuseSceneCrew(true,true,true,true),"A crew assigned hospital transport cannot also treat the next patient.");
        Check(!EmsDeparturePolicy.ReuseSceneCrew(true,false,false,true),"The crew leaves after the final on-scene patient.");
        Check(!EmsDeparturePolicy.ReuseSceneCrew(false,false,true,true),"An incomplete assessment must not be reported as successful crew reuse.");
        Check(!EmsDeparturePolicy.ReuseSceneCrew(true,false,true,false),"Unavailable responders require recovery rather than being reused.");
        foreach(var batch in new[]{new[]{false,false,false},new[]{false,true,false},new[]{false,false,true},new[]{true,true,true}})
        {
            int ambulances=1;
            for(int i=0;i<batch.Length;i++)
                if(i+1<batch.Length&&!EmsDeparturePolicy.ReuseSceneCrew(true,batch[i],true,true))ambulances++;
            int expected=batch[0]&&batch[1]?3:batch[0]||batch[1]?2:1;
            Check(ambulances==expected,"Replacement ambulances are dispatched only for hospital transports with patients still waiting.");
        }
        var hold=new MedicalRecoveryHold();
        Check(!hold.Update(true,true,100,1500),"A tap must not move an ambulance.");
        Check(!hold.Update(true,true,1599,1500),"Recovery must wait for the entire hold.");
        Check(hold.Update(true,true,1600,1500),"A full deliberate hold requests recovery.");
        Check(!hold.Update(true,true,5000,1500),"Holding the key cannot repeatedly warp the crew.");
        hold.Update(false,true,5001,1500);
        Check(!hold.Update(true,false,5100,1500),"A hold without an arriving crew cannot arm recovery.");
        Check(!hold.Update(true,true,7100,1500),"A held menu key cannot trigger when an ambulance becomes available.");
        hold.Update(false,true,7200,1500);hold.Update(true,true,7300,1500);
        Check(!hold.Update(true,false,7400,1500),"Treatment invalidates arrival recovery.");
        Check(!hold.Update(true,true,9000,1500),"A cancelled hold must be released before retrying.");
        foreach(int maximum in new[]{100,200,300,500})
            foreach(int percent in new[]{1,20,35,70,100})
            {
                int native=K9HealthScale.ToEntity(maximum,percent);
                Check(native>100&&native<=K9HealthScale.Maximum(maximum),"Treatment must stay in the living health range for every supported maximum.");
                Check(System.Math.Abs(K9HealthScale.ToProfile(maximum,native)-percent)<=1,"Restored profile health must survive the next vitals sample.");
            }
        Check(K9HealthScale.ToEntity(200,35)==135,"35 percent first aid must not write terminal native health 70.");
        Check(K9HealthScale.ToProfile(200,100)==0,"Terminal native health must not be reported as half healthy.");
        var signal=new NexusSceneClearSignal();
        string prefix="[11/1/2026 1:36:34 AM.052] LSPD First Response: NexusDispatch: ";
        Check(!signal.Feed(prefix+"[DispatchPipeline] Transcript: \"Code four\"\n"),"Transcript alone must not dismiss EMS.");
        Check(!signal.Feed(prefix+"[IntentClient] Intent → [code4, available]\n"),"AI intent alone must not dismiss EMS.");
        Check(!signal.Feed(prefix+"[DispatchPipeline] Firing action: code"),"A split line must wait for completion.");
        Check(signal.Feed("4\r\n"),"Actual Code 4 action must survive chunk boundaries.");
        Check(!signal.Feed("Advanced K9: NexusDispatch: [DispatchPipeline] Firing action: code4\n"),"Other plugin text must not trigger the Nexus signal.");
        Check(signal.Feed(prefix+"[BackupLifecycle] Nexus requested global backup dismissal: Code4; incident=\r\n"),"Observed backup dismissal must reach AdvancedK9 responders.");
        signal.Feed(prefix+"[DispatchPipeline] Firing action: code");signal.Reset();
        Check(!signal.Feed("4\n"),"Log rollover cannot combine an old partial command with fresh text.");
        Console.WriteLine("EMS hospital disposition, assigned-seat departure and Nexus Code 4 regressions passed.");
    }
}
