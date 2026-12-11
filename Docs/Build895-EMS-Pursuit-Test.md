# Build 895 — EMS pursuit handoff test (v0.24.1.13)

Includes Build 894 startup optimizations and Build 893 K9 recovery changes. In-game validation pending.

- Uses the documented LSPDFR RemovePedFromPursuit(Ped) signature. The old handler incorrectly searched for a pursuit-handle-plus-ped overload and could miss AI/callout pursuits.
- Medical requests and acknowledgements use dedicated per-patient files, isolated from inventory, custody and other compatibility requests.
- Identity checks use handle, model and memory address. Stale packets/receipts expire.
- Monitoring continues through ambulance departure; observable re-entry to pursuit triggers targeted removal again. A successful API call without a supported verification query is logged as applied, not independently verified.
- EMS handoff does not restore the patient's old flee/combat resistance action. Late police hold refreshes are ignored during the medical ownership lease.
- Other suspects, pursuits, police entities and the scene remain intact. No scene-clear command is required for loading/departure.

Test an actively pursued bitten suspect with EMS transport. Leave the scene active. Officers should stop targeting that patient, while the stretcher/ambulance continue normally. Also test two suspects: the other suspect must remain wanted. Send RagePluginHook.log if police follow the ambulance. Third-party scripts that independently retask officers outside LSPDFR may need separate API integration.

Install the main plugin and companion bridge together. Preserve existing INI/profile/seat/kennel settings.

API source: official LMS LSPDFR 0.4.9 API XML attachment (April 2022), Functions.RemovePedFromPursuit(Rage.Ped).

Multiple bite patients:
- Apprehension no longer waits for an earlier patient's EMS/custody handoff. A different valid aimed suspect can be apprehended; prior patients retain separate identity-checked holds and reports.
- A new apprehension releases an earlier physical bite into medical hold automatically. Re-biting an existing medical patient remains blocked.
- One EMS request queues all currently waiting living bite patients. Assessments run sequentially, while hospital transports can continue independently. Patients bitten after that request can be added by another EMS request.
- Per-patient custody request files prevent medical-hold refreshes overwriting each other.

Additional test: bite/release three suspects before requesting EMS. All three should remain separately tracked. Call EMS once and confirm each is assessed without stopping Rex from responding to a fourth valid target. A treated/transported patient's outcome must not clear another patient's hold.
