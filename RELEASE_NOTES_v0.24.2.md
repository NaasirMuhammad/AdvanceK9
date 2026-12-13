# AdvancedK9 v0.24.2

Release by mtennekten. This maintenance release includes confirmed multi-suspect apprehension, EMS treatment and hospital transport, medical custody handoff, replacement ambulance dispatch and K9 medical recovery updates since v0.24.1. See CHANGELOG.md and VOICE_COMMANDS.md.

## Included

Core plugin, compatibility bridge, shared API, three experimental callouts, portraits, default settings, required LemonUI and NAudio runtime assemblies, and the AdvancedK9 props DLC (large kennel, dual food/water bowl and retractable leash). Third-party dog models and external integration plugins are not bundled. Promotional artwork is provided separately and is not included in the ZIP.

## Known limitations

- Follow hesitation can occasionally cause automatic leash release, especially during direction changes or running.
- Vehicle entry can briefly finish seated before the K9 turns and settles. Low-clearance vehicle/model combinations can clip; saved seat calibration matters.
- Custom sniffing, positive-alert and low-clearance-exit animations remain deferred.
- Same-crew treatment of multiple patients who do not require transport is not yet confirmed in-game and is not claimed as a completed release feature.
- NexusMDT report visibility and expanded NPCAI interactions are not advertised as verified features.

## Experimental callouts

- Missing Vulnerable Teen (Lost Child)
- Fugitive Trail from an Abandoned Vehicle
- Armed Burglary Suspect Hiding

## Installation / upgrade

Close GTA V and RAGE Plugin Hook, then merge the ZIP contents into the GTA V folder. Follow INSTALL.txt, including DLC registration. Existing AdvancedK9.ini, profiles, rosters and saved vehicle/kennel settings are not replaced. AdvancedK9.default.ini supplies defaults for new installs. Back up personal settings before updating.
