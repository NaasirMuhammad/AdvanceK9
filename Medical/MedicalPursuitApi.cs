using System;
using System.Collections;
using System.Linq;
using System.Reflection;

namespace AdvancedK9.Medical
{
    internal static class MedicalPursuitApi
    {
        // Official LSPDFR XML: Functions.RemovePedFromPursuit(Rage.Ped).
        // No whole-pursuit termination or fabricated arrest/death state.
        internal static bool Remove(Type functions,Type pedType,object patient,Func<bool> valid,
            ref bool applied,out string detail)
        {
            detail="Medical pursuit removal unavailable.";
            if(!valid()){detail="Patient identity is stale; no pursuit API called.";return false;}
            const BindingFlags flags=BindingFlags.Public|BindingFlags.Static;
            var remove=functions.GetMethod("RemovePedFromPursuit",flags,null,new[]{pedType},null);
            if(remove==null){detail="Documented RemovePedFromPursuit(Ped) API unavailable.";return false;}
            bool? chasing=Observe(functions,pedType,patient);
            if(chasing==false){detail="Patient verified outside pursuit.";return true;}
            if(applied&&!chasing.HasValue)
            {detail="Targeted removal applied; installed API has no per-ped verification. No repeated unverified removal.";return true;}
            if(!valid()){detail="Patient identity changed before removal.";return false;}
            remove.Invoke(null,new[]{patient});applied=true;
            if(!valid()){detail="Patient changed after removal; acknowledgement withheld.";return false;}
            chasing=Observe(functions,pedType,patient);
            if(chasing==true){detail="Patient still in pursuit after targeted removal; retry pending.";return false;}
            detail=chasing==false?"Patient removed from pursuit and verified; other suspects preserved.":
                "RemovePedFromPursuit(Ped) applied to medical patient; per-ped verification unavailable.";
            return true;
        }

        private static bool? Observe(Type functions,Type pedType,object patient)
        {
            const BindingFlags flags=BindingFlags.Public|BindingFlags.Static;
            var perPed=functions.GetMethod("IsPedInPursuit",flags,null,new[]{pedType},null);
            if(perPed!=null&&perPed.ReturnType==typeof(bool))return (bool)perPed.Invoke(null,new[]{patient});
            // A player pursuit containing this patient is evidence of pursuit.
            // Its absence says nothing about pursuits controlled by AI/callouts.
            var get=functions.GetMethod("GetActivePursuit",flags,null,Type.EmptyTypes,null);
            if(get==null)return null;
            var pursuit=get.Invoke(null,null);
            if(pursuit==null||(pursuit.GetType().IsValueType&&pursuit.Equals(Activator.CreateInstance(pursuit.GetType()))))return null;
            var members=functions.GetMethod("GetPursuitPeds",flags,null,new[]{pursuit.GetType()},null);
            var roster=members?.Invoke(null,new[]{pursuit}) as IEnumerable;
            return roster!=null&&roster.Cast<object>().Any(p=>Equals(p,patient))?(bool?)true:null;
        }
    }
}
