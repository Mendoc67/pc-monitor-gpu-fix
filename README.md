# PC Monitor – GPU Temperature Fix

Patch tool for the **PC Monitor** Windows desktop app that stops it from
showing GPU temperature on AMD graphics cards (e.g. Radeon RX 7800 XT).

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

Instead of matching the sensor *name*, match the sensor's *device class*.
A display adapter device (class `32`, `CLASS_DEVICE_DISPLAY_ADAPTER`) with a
temperature sensor is a GPU, whatever its sensor name is.

The patcher replaces the GPU-temperature filter IL in
`ComputereMonitor.frmMain::GetPCParam`:

```csharp
// before (broken)
if (!sensorname.ToLower().Contains("gpu"))
    continue;

// after (patched)
if (Program.pSDK.GetDeviceClass(i) != 32)
    continue;
```

No other behaviour is changed.

## Contents

| Path | Purpose |
|------|---------|
| `src/Patcher/` | Mono.Cecil patcher that rewrites `GetPCParam` in a copy of `PC Monitor.exe`. |
| `src/Verify/` | Headless x86 verifier that loads the **patched** exe, runs the real `GetPCParam` against the real SDK and prints the captured `GPUT` entries. |
| `scripts/build.ps1` | Builds both tools. |
| `scripts/deploy.ps1` | Elevated script: stops the app, verifies the patch, backs up the installed exe, installs the patched exe, restarts the app. |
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

4. **Verify the patch** (recommended, needs admin because of the SDK driver)

   The verifier loads the *patched* exe, initialises the SDK, calls
   `GetPCParam` and reports the sensors that land in `ClsMain.GPUT`. If you see
   `GPUT.Count` greater than 0 for your GPU the fix works.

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

- The first GPU temperature displayed is `GPUT[0]`, which is the SDK's
  first-reported sensor (on the RX 7800 XT that is the `Memory` junction
  temperature). This is a cosmetic detail; any of the three values is a valid
  GPU temperature.
- Patch at your own risk. Verify the SHA-256 of your backup afterwards and
  uninstall/reinstall the app to restore if needed.
- This was tested against PC Monitor built against CPUID SDK, on a system with
  an AMD Ryzen 7 5800X3D and a Radeon RX 7800 XT.

## License

MIT. The patcher uses [Mono.Cecil](https://github.com/jbevain/cecil) (MIT).
