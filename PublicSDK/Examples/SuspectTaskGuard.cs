using System;
using AdvancedK9.Integration;
using Rage;

namespace YourCalloutPack
{
    // One instance per captured suspect. A matching address identifies a lifetime; never dereference it.
    public sealed class SuspectTaskGuard
    {
        private readonly int handle;
        private readonly uint model;
        private readonly long address;
        private bool medicalHandoffObserved;
        public bool WasHandedToMedical => medicalHandoffObserved;

        public SuspectTaskGuard(Ped ped)
        {
            if (ped == null || !ped.Exists() || !CalloutIntegration.TryHandle(ped, out handle) || ped.MemoryAddress == IntPtr.Zero)
                throw new ArgumentException("Capture a valid suspect on a game fiber.");
            model = ped.Model.Hash; address = ped.MemoryAddress.ToInt64();
        }

        // Check before every flee/combat/pose/teleport/delete task, not only during command acknowledgement.
        public bool MustPause(K9Client client, Ped ped)
        {
            int current;
            if (ped == null || !ped.Exists() || !CalloutIntegration.TryHandle(ped, out current) ||
                current != handle || ped.Model.Hash != model || ped.MemoryAddress.ToInt64() != address) return true;
            SuspectLease lease;
            if (client.TryGetSuspectLease(handle, model, address, out lease))
            {
                if (lease.Phase == SuspectPhase.HospitalLoading || lease.Phase == SuspectPhase.HospitalTransport)
                    medicalHandoffObserved = true;
                return lease.BlocksCalloutTasks || medicalHandoffObserved;
            }
            // Transport custody remains handed off even if its lease later expires. Never restart an old flee loop.
            return medicalHandoffObserved;
        }
    }
}
