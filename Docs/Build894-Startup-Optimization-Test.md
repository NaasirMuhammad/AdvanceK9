# Build 894 — Startup optimization test (v0.24.1.12)

Based on Build 893. In-game validation is pending.

- Configuration, integrations, profile stores and menu initialize in separate game frames.
- Optional Damage Tracker/NPCI file discovery runs once in the background instead of recursively scanning Plugins on the game fiber at startup and on every retry.
- Disabled/unconfigured voice does not construct its audio/network service on duty activation. Voice can still be enabled through the menu after configuring a key.
- Duty activation separates voice, shift and kennel work; kennel map blips are created across frames.
- Stage timings are recorded as `AdvancedK9 startup: <stage> took <milliseconds> ms.` Stages that yield internally report elapsed time including those frames.

Install the package using its normal folder structure, preserving your existing INI. Compare a fresh load with Build 893 using the same plugins and location. Check loading before duty and going on duty separately. Confirm kennel blips and residents appear, deploy/recall Rex, open the menu, and verify configured voice still works. Repeat while off duty and after reloading. Return RagePluginHook.log and note which load or duty transition still hitches.

This reduces concentrated startup work; assembly loading, JIT compilation and individual native/model calls may still cause a hitch. Timings and an in-game comparison are required before calling the stutter resolved.
