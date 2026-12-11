using System.Collections.Generic;
using System.Linq;
using Rage;
using AdvancedK9.Runtime;

namespace AdvancedK9
{
    internal sealed partial class K9Controller
    {
        private sealed class BitePatientState
        {
            internal Ped Patient;
            internal PedIdentity Identity;
            internal int Health,TreatmentCandidateHealth;
            internal bool Released,Treated,Frozen,Assigned,Loading,InTreatment;
            internal uint NextMaintenance,DeathObservedAt,TreatmentEligibleAt,TreatmentCandidateAt,NextWarning,GroundAt,NextGroundPoseRepair;
            internal Vector3 GroundPosition;
        }
        private readonly Dictionary<Ped,BitePatientState> _bitePatients=new Dictionary<Ped,BitePatientState>();
        private readonly AdvancedK9.Medical.BitePatientQueue<Ped> _biteMedicalQueue=new AdvancedK9.Medical.BitePatientQueue<Ped>();
        private BitePatientState GetBitePatient(Ped patient,bool create)
        {
            if(patient==null)return null;
            BitePatientState state;
            if(_bitePatients.TryGetValue(patient,out state))return state;
            PedIdentity identity;
            if(!create||!PedIdentity.TryCapture(patient,out identity))return null;
            state=new BitePatientState{Patient=patient,Identity=identity};_bitePatients[patient]=state;return state;
        }
        private bool BitePatientNeedsProtection(Ped patient)
        {
            var state=GetBitePatient(patient,false);
            return state!=null&&state.Identity.Matches(patient)&&state.Released;
        }
        private bool IsBitePatientLoading(Ped patient)=>GetBitePatient(patient,false)?.Loading==true;
        private bool BitePatientMedicalAssigned(Ped patient)=>GetBitePatient(patient,false)?.Assigned==true;
        private void ForgetBitePatient(Ped patient)
        {
            if(patient==null)return;
            _bitePatients.Remove(patient);
            if(_releasedBiteTarget==patient)_releasedBiteTarget=_bitePatients.Values.LastOrDefault(v=>v.Released)?.Patient;
        }
        private bool HasQueuedBiteMedicalPatients()=>_bitePatients.Values.Any(s=>s.Assigned&&s.Released&&!s.Treated&&!s.Loading&&
            s.Identity.Matches(s.Patient)&&Living(s.Patient)&&!ProviderOwnsSuspect(s.Patient));

        private void StartNextBiteMedicalResponse()
        {
            if(!_running||!_onDuty||_biteMedicalResponseActive)return;
            while(_biteMedicalQueue.Count>0)
            {
                var patient=_biteMedicalQueue.Dequeue();var state=GetBitePatient(patient,false);
                if(state==null)continue;
                if(!state.Identity.Matches(patient)||!Living(patient)||ProviderOwnsSuspect(patient)||state.Treated||state.Loading)
                {state.Assigned=false;continue;}
                _biteMedicalResponseActive=true;_medicalArrivalRecoveryRequested=false;
                GameFiber.StartNew(()=>BitePatientMedicalResponse(patient),"AdvancedK9.BitePatientMedicalResponse");return;
            }
            // Every queued patient may have been arrested/removed since the previous
            // assessment. A retained crew must still leave when no valid work remains.
            if(_biteMedicalSceneBag!=null&&_biteMedicalSceneBag.Exists())_biteMedicalSceneBag.Delete();_biteMedicalSceneBag=null;
            if(_biteMedicalBlip!=null&&_biteMedicalBlip.Exists())_biteMedicalBlip.Delete();_biteMedicalBlip=null;
            ReturnMedicsToService();
        }
    }
}
