# Cooperative callout and non-callout integrations

## Callout lifecycle

1. Create a fresh `ContextId` per incident and retain one `CalloutDirectory` instance.
2. Publish known details on acceptance and refresh every two seconds. Update the briefing and latest event on real transitions. Keep unknown facts unknown.
3. Allow the handler to deploy/select a K9. If the API is unavailable, preserve your normal callout behavior or show an optional-integration notice.
4. Once the handler discovers a scent article, register it with `AssignScent`. Do not force apprehension or search on acceptance.
5. Poll one submitted command to a terminal acknowledgement. Use state observations and your own scene logic for progression. Do not equate acknowledgement with success/completion.
6. Pause suspect AI/cleanup while a matching K9/custody lease owns that suspect.
7. Publish Completed or Cancelled on end. Do not automatically recall the dog, clear evidence globally, or steal a newer player's command.

## Suspect control, EMS and cleanup

Capture the suspect's handle, model hash and nonzero entity address while it is valid on a game fiber. Recheck that identity before each use. Read the custody lease before assigning flee/combat/standing/animation tasks, releasing/deleting the entity, changing a pursuit or dispatching competing medical services.

Pause conflicting callout tasks while `BlocksCalloutTasks` is true. Let AdvancedK9 and the actual arrest/EMS provider complete their work. Use the real provider's arrest/cuff state rather than pretending a bitten patient is dead or arrested.

When medical loading/transport is observed, retain a per-suspect handoff marker for the rest of that entity's episode. Do not restart an older chase after the lease expires, recall police after the ambulance, dismiss a patient/occupied ambulance during cleanup, or force-end a whole pursuit containing unrelated suspects. The sample guard demonstrates the handoff marker; adapt it alongside your own arrest provider and pursuit integration. A missing lease alone is not proof of medical clearance or permission to restart old tasks.

The SDK is read-only for custody. It does not publish leases, fake arrests/deaths, transfer ownership, remove suspects from pursuits or expose private EMS objects. Your mod must honor this contract for compatibility; the SDK cannot stop another mod from ignoring it.

## Non-callout plugins

- A dispatcher/AI plugin can read `CalloutDirectory.GetActive()` and a selected context's briefing, risk and location, then generate its own dialogue through its own API.
- A HUD plugin can read K9 status and context details. Do not task the dog every frame to synchronize your UI.
- A service plugin can read matching custody leases to avoid duplicate patient tasking. Do not infer treatment completion from a K9 command acknowledgement.
- A custom callout pack can publish descriptions even when AdvancedK9 is absent. K9 command support remains optional and must pass fresh-host availability checks.

## Suggested in-game acceptance checks

- Start with AdvancedK9 absent, off duty, deployed and later dismissed; integration remains optional and does not crash.
- Publish one incident, refresh it, change briefing/risk, complete it and stop publishing; consumers see the correct context and expiry.
- Have a second cooperating plugin read your published details. Confirm only reported information is shared.
- Register an article, then use the handler's normal collect/track commands; verify it follows the intended subject.
- Interrupt with a player command; do not reassert the old command automatically.
- Apprehend a valid suspect, observe custody/medical phases, and verify the callout stops its flee/combat loops.
- Test two suspects: transferring one to EMS must not end the other suspect's pursuit.
- End your callout during treatment/loading; do not delete the patient or resume the police chase after ambulance departure.
- Have two SDK integrations submit commands; busy results must not cause rapid retry loops.
- Remove or replace a target entity; its previous lease must not match the new entity.

Automated transport/schema tests are not substitutes for these in-game acceptance checks.
