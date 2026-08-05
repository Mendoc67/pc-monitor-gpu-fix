# PC Monitor – GPU Temperature Fix

Patch tool for the **PC Monitor** Windows desktop app that fixes GPU
temperature on AMD graphics cards (e.g. Radeon RX 7800 XT) and the fan
selection dropdown.

## The problem

PC Monitor collects temperatures from the CPUID Hardware Monitor SDK
(`cpuidsdk.dll`). In `frmMain.GetPCParam` it decides which sensors are GPU
sensors with a **name check only**:

```csharp
if (!sensorname.ToLower().Contains("gpu"))
    continue;   // not a GPU sensor, skip
```

That works for NVIDIA and for AMD SDK builds that name the GPU temp sensor
`GPU` / `GPU Temperature`. But on some AMD builds the SDK reports the
temperature sensors of a display adapter under the names **`Global`**,
**`Hot Spot`** and **`Memory`**, none of which contain `"gpu"`. As a result
`ClsMain.GPUT` stays empty and the GPU temperature area of the app falls back
to CPU-only values.

The GPU *utilization* sensor is unaffected because the SDK names it `GPU`
(which already contains `"gpu"`).

## The fix

The patcher applies three changes to `ComputereMonitor.frmMain::GetPCParam`
(and adds one small helper method):

### 1. GPU temperature filter becomes device-class based

Instead of matching the sensor *name*, match the sensor's *device class*.
A display adapter device (class `32`, `CLASS_DEVICE_DISPLAY_ADAPTER`) with a
temperature sensor is a GPU, whatever its sensor name is.

```csharp
// before (broken)
if (!sensorname.ToLower().Contains("gpu"))
    continue;

// after (patched)
if (Program.pSDK.GetDeviceClass(i) != 32)
    continue;
```

### 2. Fan RPM dropdown is filled and visible

`ClsMain.FansRPM2` is created but never populated anywhere in `GetPCParam`, so
the app's fan-selection dropdown is always empty. The patcher injects one line
inside the SDK fan-sensor (class `12288`) loop:

```csharp
FansRPM2.Add(new KeyValue(devicename + "_" + sensorname, s));
```

This app version also never places the fan combo box (`ClsMain.cmbValue2`) on
the window at all, so the patcher additionally adds it to the main panel after
`InitializeComponent` (positioned under the GPU temperature value) so the
existing display logic can drive it. On this system it lists the
motherboard/CPU fans and the GPU fan with live RPM.

### 3. Which GPU sensor is shown is selectable

The app displays `ClsMain.GPUT[0]` — the SDK's first-reported sensor, which on
the RX 7800 XT is the `Memory` junction temperature. The patcher adds a
`ReorderGPUTemp(string preferred)` helper and calls it at the end of
`GetPCParam`, moving the preferred sensor (default **`Global`**, i.e. the edge
temperature) to the front of `GPUT`. `Hot Spot` is available as an alternative.

All three features are enabled by default and can be toggled individually
(see [Usage](#usage)).

## Contents

| Path | Purpose |
|------|---------|
| `src/Patcher/` | Mono.Cecil patcher that rewrites `GetPCParam` in a copy of `PC Monitor.exe`. |
| `src/Verify/` | Headless x86 verifier that loads the **patched** exe, runs the real `GetPCParam` against the real SDK and prints the captured `GPUT`, `GPUUtilize` and `FansRPM2` entries. |
| `scripts/build.ps1` | Builds both tools. |
| `scripts/check.ps1` | Read-only check: reports installed vs. backup SHA-256 and runs `Patcher --check`. |
| `scripts/deploy.ps1` | Elevated script: stops the app, verifies the patch, backs up the installed exe, installs the patched exe, restarts the app. |
| `scripts/restore.ps1` | Elevated script: restores the original exe from the backup and restarts the app. |
| `scripts/autostart.ps1` | Registers a logon Task Scheduler entry that starts the app elevated **without a UAC prompt**. |

This repository does **not** contain any copyrighted binaries. You patch your
own copy of `PC Monitor.exe`. No decompiled source of the app or the CPUID SDK
is included.

## Requirements

- Windows 10/11 (64-bit)
- The PC Monitor app installed (program files path below is the default)
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (to build the patcher)
- .NET Framework 4.7.2 runtime (included with Windows 10/11) — used by the verifier
- Administrator rights (the CPUID SDK driver and the `Program Files` write both require elevation)

## Usage

1. **Build**

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\build.ps1
   ```

   Produces `artifacts\Patcher.exe` and `artifacts\verify.exe`.

2. **Back up your installed exe** (do this before anything else)

   ```powershell
   Copy-Item "C:\Program Files (x86)\Default Company Name\PC Monitor Setup\PC Monitor.exe" "$env:USERPROFILE\Desktop\PC Monitor.backup.exe"
   ```

3. **Patch a copy**

   ```powershell
   .\artifacts\Patcher.exe "C:\Program Files (x86)\Default Company Name\PC Monitor Setup\PC Monitor.exe" "C:\Program Files (x86)\Default Company Name\PC Monitor Setup\PC Monitor.patched.exe"
   ```

   (Or patch anywhere you like, e.g. on your Desktop, and verify before
   installing.)

   `Patcher` options (all features are on by default):

   | Flag | Effect |
   |------|--------|
   | `--sensor Global` | Display the `Global` (edge) sensor as the GPU temperature (default). |
   | `--sensor HotSpot` | Display the `Hot Spot` sensor instead. |
   | `--sensor Memory` | Keep the SDK's first-reported sensor. |
   | `--sensor none` | Disable the reorder feature. |
   | `--no-fan` | Do not populate the fan RPM list. |
   | `--no-reorder` | Do not reorder `GPUT`. |
   | `--check <exe>` | Report which features are present; exits 0 only if all are. |

   The GPU-temp device-class filter is always applied.

4. **Verify the patch** (recommended, needs admin because of the SDK driver)

   The verifier loads the *patched* exe, initialises the SDK, calls
   `GetPCParam` and reports the sensors that land in `ClsMain.GPUT`. If you see
   `GPUT.Count` greater than 0 for your GPU the fix works, `FansRPM2.Count`
   greater than 0 confirms the fan list is filled, and `GPUT[0] sensor` shows
   which sensor drives the display.

   ```powershell
   Start-Process powershell -Verb RunAs -ArgumentList '-File','D:\path\to\scripts\deploy.ps1'
   ```

   or run the pieces manually, e.g.:

   ```powershell
   # copy the SDK dll next to the verifier so Init() can find it
   Copy-Item "C:\Program Files (x86)\Default Company Name\PC Monitor Setup\cpuidsdk.dll" .\artifacts\
   .\artifacts\verify.exe ".\artifacts\PC Monitor.patched.exe" ".\artifacts\verify_result.txt"
   ```

5. **Install**

   Close the app (elevated: `taskkill /IM "PC Monitor.exe" /F`), back up the
   original, then copy the patched exe over the installed one and restart the
   app. `scripts\deploy.ps1` does all of this for you when run as
   Administrator.

6. **Check / restore**

   ```powershell
   # what is installed right now? (no admin needed)
   powershell -ExecutionPolicy Bypass -File scripts\check.ps1

   # undo the patch (admin)
   Start-Process powershell -Verb RunAs -ArgumentList '-ExecutionPolicy','Bypass','-File','D:\pc-monitor-gpu-fix\scripts\restore.ps1'
   ```

## Autostart without the UAC prompt

The app's manifest requests `requireAdministrator`, so Windows shows a UAC
prompt on every direct launch (double-click, Startup folder shortcut, etc.).
**Code signing does not suppress this** — only auto-elevating Microsoft
binaries are exempt. The supported way to run an elevated app automatically
at logon without a prompt is a Task Scheduler entry with
`RunLevel = Highest`:

```powershell
# run once as Administrator
Start-Process powershell -Verb RunAs -ArgumentList '-ExecutionPolicy','Bypass','-File','D:\pc-monitor-gpu-fix\scripts\autostart.ps1'
```

The script registers a task named `PC Monitor` that launches the app at your
logon in your interactive session, elevated, silently. Remove it with the
`-Uninstall` switch. You can also start it on demand any time:

```powershell
Start-ScheduledTask -TaskName "PC Monitor"
```

## Notes

- The GPU temperature shown is `GPUT[0]`. By default the patcher reorders the
  list so the `Global` (edge) sensor is at index 0; use `--sensor HotSpot` for
  the hot-spot temperature instead. Without the reorder the SDK's
  first-reported sensor (`Memory` junction on the RX 7800 XT) is shown.
- The fan dropdown is added to the window (under the GPU temperature) and now
  lists the CPU/motherboard/GPU fans the SDK reports with live RPM (the RX
  7800 XT fan usually idles at 0 RPM).
- Patch at your own risk. Verify the SHA-256 of your backup afterwards and use
  `scripts\restore.ps1` or reinstall the app to restore if needed.
- This was tested against PC Monitor built against CPUID SDK, on a system with
  an AMD Ryzen 7 5800X3D and a Radeon RX 7800 XT.

## License

MIT. The patcher uses [Mono.Cecil](https://github.com/jbevain/cecil) (MIT).
