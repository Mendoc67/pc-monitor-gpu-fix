using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;

/// <summary>
/// End-to-end verifier for the patched PC Monitor.exe.
///
/// Loads the given assembly (must be x86, so this program must be built and
/// run as x86), initialises the real CPUID SDK exactly like the app does,
/// invokes ComputereMonitor.frmMain::GetPCParam() and dumps the sensors that
/// landed in ClsMain.GPUT / ClsMain.GPUUtilize.
///
/// If GPUT.Count > 0 the GPU temperature fix is working on this machine.
///
/// Requires: admin rights (SDK driver) and cpuidsdk.dll next to this exe or
/// in the app directory passed as the Init path.
///
/// Usage: verify.exe <PC Monitor patched.exe> <output.txt>
/// </summary>
class Verify
{
    static StringBuilder _sb = new StringBuilder();

    static void Log(string m)
    {
        _sb.AppendLine(m);
    }

    static int Main(string[] args)
    {
        string patchedExe = args.Length > 0 ? args[0] : "PC Monitor.exe";
        string outFile = args.Length > 1 ? args[1] : "verify_result.txt";
        string outDir = Path.GetDirectoryName(Path.GetFullPath(patchedExe));

        try
        {
            Assembly asm = Assembly.LoadFrom(patchedExe);
            Log("Loaded: " + asm.FullName);

            Type sdkType = asm.GetType("CPUIDSDK");
            Type programType = asm.GetType("ComputereMonitor.Program");
            Type frmMainType = asm.GetType("ComputereMonitor.frmMain");
            Type clsMainType = asm.GetType("ComputereMonitor.ClsMain");

            object sdk = Activator.CreateInstance(sdkType);
            sdkType.GetMethod("CreateInstance").Invoke(sdk, null);

            int err = 0;
            int ext = 0;
            object[] initArgs = new object[] { outDir + "\\", "cpuidsdk.dll", (uint)2147483647, err, ext };
            bool ok = (bool)sdkType.GetMethod("Init").Invoke(sdk, initArgs);
            err = (int)initArgs[3];
            ext = (int)initArgs[4];
            Log("Init ok=" + ok + " err=" + err + " ext=" + ext);
            if (!ok)
            {
                Log("Init failed. Run elevated (the SDK driver needs admin).");
                File.WriteAllText(outFile, _sb.ToString());
                return 1;
            }

            sdkType.GetMethod("RefreshInformation").Invoke(sdk, null);

            FieldInfo pSdkField = programType.GetField("pSDK", BindingFlags.Public | BindingFlags.Static);
            pSdkField.SetValue(null, sdk);

            object frm = FormatterServices.GetUninitializedObject(frmMainType);
            FieldInfo nowShowMode = clsMainType.GetField("NowShowMode", BindingFlags.Public | BindingFlags.Static);
            if (nowShowMode != null)
            {
                // no known mode -> the display-update block touches no UI and cannot NPE
                nowShowMode.SetValue(null, -1);
            }
            frmMainType.GetMethod("GetPCParam", BindingFlags.Public | BindingFlags.Instance).Invoke(frm, null);

            FieldInfo gputField = clsMainType.GetField("GPUT", BindingFlags.Public | BindingFlags.Static);
            FieldInfo gpuUtilField = clsMainType.GetField("GPUUtilize", BindingFlags.Public | BindingFlags.Static);
            FieldInfo fansRpm2Field = clsMainType.GetField("FansRPM2", BindingFlags.Public | BindingFlags.Static);

            DumpList("GPUT", gputField);
            DumpList("GPUUtilize", gpuUtilField);
            DumpList("FansRPM2", fansRpm2Field);

            object gput0 = gputField.GetValue(null);
            int gpuTempC = -1;
            if (gput0 != null && ((IList)gput0).Count > 0)
            {
                object kv = ((IList)gput0)[0];
                double val = Convert.ToDouble(kv.GetType().GetField("Value").GetValue(kv));
                gpuTempC = (int)Math.Floor(val);
                Log("GPUT[0] sensor = " + (string)kv.GetType().GetField("Key").GetValue(kv));
            }
            Log("GPUT[0] floor value (GPUTempC) = " + gpuTempC);

            sdkType.GetMethod("Close").Invoke(sdk, null);
            sdkType.GetMethod("DestroyInstance").Invoke(sdk, null);

            File.WriteAllText(outFile, _sb.ToString());
            return 0;
        }
        catch (Exception ex)
        {
            Log("EXCEPTION: " + ex);
            File.WriteAllText(outFile, _sb.ToString());
            return 2;
        }
    }

    static void DumpList(string label, FieldInfo f)
    {
        IList list = (IList)f.GetValue(null);
        Log(label + ".Count=" + (list != null ? list.Count.ToString() : "null"));
        if (list != null)
        {
            foreach (object item in list)
            {
                Type t = item.GetType();
                string k = (string)t.GetField("Key").GetValue(item);
                string v = (string)t.GetField("Value").GetValue(item);
                Log(label + "   " + k + " = " + v);
            }
        }
    }
}
