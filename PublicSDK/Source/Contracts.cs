using System;

namespace AdvancedK9.Integration
{
    /// <summary>Supported command names for the v0.24.2 protocol-1 host.</summary>
    public enum K9Command
    {
        Follow, Heel, Sit, LieDown, Stay, Recall, Bark, Release,
        AssignScent, CollectScent, Track, FindTrail, Apprehend,
        SearchArea, SearchBuilding, RequestMedical, HandoffArrest
    }

    /// <summary>An acknowledgement is not a search result or proof of task completion.</summary>
    public enum RequestStatus { Pending, Acknowledged, Rejected, TimedOut }

    public sealed class K9Snapshot
    {
        public DateTime UpdatedUtc { get; internal set; }
        public bool OnDuty { get; internal set; }
        public bool Deployed { get; internal set; }
        public string Name { get; internal set; }
        public string State { get; internal set; }
        public int DogHandle { get; internal set; }
        public int HandlerHandle { get; internal set; }
        public int Health { get; internal set; }
        public int Stamina { get; internal set; }
        public int Trust { get; internal set; }
        public int TrainingLevel { get; internal set; }
        public string Certifications { get; internal set; }
        public string ActiveContextId { get; internal set; }
    }

    public sealed class K9Request
    {
        public K9Command Command { get; set; }
        public string ContextId { get; set; } = "";
        /// <summary>Live suspect ped handle. Vehicle handles are not supported here.</summary>
        public int TargetHandle { get; set; }
        /// <summary>Scent collection point; does not teleport or move the dog.</summary>
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        /// <summary>Current scent subject position; host uses this for its scent fallback.</summary>
        public float TargetX { get; set; }
        public float TargetY { get; set; }
        public float TargetZ { get; set; }
        public string Details { get; set; } = "";
    }

    public sealed class K9Acknowledgement
    {
        public string RequestId { get; internal set; }
        public RequestStatus Status { get; internal set; }
        public string Detail { get; internal set; }
    }

    public enum SuspectPhase
    {
        Chasing, Bite, MedicalHold, Treatment, AwaitingArrest, HospitalLoading,
        HospitalTransport, ProviderInteraction, Arresting, Cuffed, Released, Unavailable
    }

    public sealed class SuspectLease
    {
        public int Handle { get; internal set; }
        public uint Model { get; internal set; }
        public long Address { get; internal set; }
        public DateTime UpdatedUtc { get; internal set; }
        public string Episode { get; internal set; }
        public SuspectPhase Phase { get; internal set; }
        public bool BlocksCalloutTasks => Phase != SuspectPhase.Released && Phase != SuspectPhase.Unavailable;
        public bool MedicalOwner => Phase == SuspectPhase.MedicalHold || Phase == SuspectPhase.Treatment ||
            Phase == SuspectPhase.AwaitingArrest || Phase == SuspectPhase.HospitalLoading || Phase == SuspectPhase.HospitalTransport;
    }
}
