# Build 896 — Shared EMS crew test (v0.24.1.14)

Includes Build 895 multi-patient apprehension and targeted ambulance pursuit handoff, Build 894 startup optimizations and Build 893 K9 recovery. In-game validation pending.

- One ambulance and the same two paramedics treat the queued patients in sequence when hospital transport is not required.
- Paramedics leave their completed treatment pose and walk to the next patient; the ambulance remains parked. The medical bag is retained between patients.
- When a patient requires hospital care, the current crew/ambulance are assigned to that transport. A replacement ambulance is dispatched if other queued patients still need assessment.
- Once no valid patients remain, the on-scene crew boards and departs. Patients already arrested, removed or otherwise unavailable are skipped without stranding a retained crew.
- Apprehension remains available while medical care runs independently.

Test multiple bite patients with one EMS request. Confirm the same ambulance and medics treat patients cleared on scene. If hospital transport is selected, confirm that crew takes the patient while a replacement responds for the others. No extra ambulance should respond after the final patient. Existing patient/pursuit safeguards remain enabled.

For a repeatable on-scene test, BitePatientTransportChance=0 reduces optional transport but critically injured patients still require hospital care. Restore your preferred setting afterward.
