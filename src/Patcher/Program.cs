using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

/// <summary>
/// Patches ComputereMonitor.frmMain::GetPCParam in a copy of "PC Monitor.exe"
/// so the GPU temperature filter accepts any temperature sensor on a
/// DISPLAY_ADAPTER device (class 32) instead of only sensors whose name
/// contains "gpu".
///
/// Usage: Patcher <input.exe> <output.exe>
/// </summary>
class Patcher
{
    static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: Patcher <input.exe> <output.exe>");
            return 1;
        }

        string input = args[0];
        string output = args[1];

        using (ModuleDefinition module = ModuleDefinition.ReadModule(input, new ReaderParameters
        {
            ReadSymbols = false,
            InMemory = true,
            AssemblyResolver = new DefaultAssemblyResolver()
        }))
        {
            TypeDefinition frmMain = module.Types.FirstOrDefault(t => t.FullName == "ComputereMonitor.frmMain");
            if (frmMain == null) throw new Exception("frmMain type not found");

            MethodDefinition getPCParam = frmMain.Methods.FirstOrDefault(m => m.Name == "GetPCParam");
            if (getPCParam == null) throw new Exception("GetPCParam not found");

            TypeDefinition programType = module.Types.First(t => t.FullName == "ComputereMonitor.Program");
            FieldDefinition pSdkField = programType.Fields.First(f => f.Name == "pSDK");

            TypeDefinition sdkType = module.Types.First(t => t.FullName == "CPUIDSDK");
            MethodDefinition getDeviceClass = sdkType.Methods.First(m =>
                m.Name == "GetDeviceClass" && m.Parameters.Count == 1 &&
                m.Parameters[0].ParameterType.FullName == "System.Int32");

            const int CLASS_DEVICE_DISPLAY_ADAPTER = 32;

            MethodBody body = getPCParam.Body;
            ILProcessor il = body.GetILProcessor();
            var instructions = body.Instructions;

            bool patched = false;
            for (int idx = 0; idx < instructions.Count; idx++)
            {
                Instruction cur = instructions[idx];
                if (cur.OpCode != OpCodes.Ldfld) continue;
                FieldReference fld = cur.Operand as FieldReference;
                if (fld == null || fld.Name != "sensorname") continue;
                if (idx < 1) continue;

                Instruction ld = instructions[idx - 1];
                if (ld.OpCode != OpCodes.Ldloc_0) continue;

                Instruction next = instructions[idx + 1];
                if (next.OpCode != OpCodes.Callvirt) continue;
                MethodReference m1 = next.Operand as MethodReference;
                if (m1 == null || m1.Name != "ToLower") continue;

                Instruction next2 = instructions[idx + 2];
                if (next2.OpCode != OpCodes.Ldstr) continue;
                string str = next2.Operand as string;
                if (str != "gpu") continue;

                Instruction next3 = instructions[idx + 3];
                if (next3.OpCode != OpCodes.Callvirt) continue;
                MethodReference m2 = next3.Operand as MethodReference;
                if (m2 == null || m2.Name != "Contains") continue;

                Instruction next4 = instructions[idx + 4];
                if (next4.OpCode != OpCodes.Brfalse && next4.OpCode != OpCodes.Brfalse_S) continue;

                Instruction after = instructions[idx + 5];
                if (after.OpCode != OpCodes.Ldsfld) continue;
                FieldReference afterFld = after.Operand as FieldReference;
                if (afterFld == null || afterFld.Name != "GPUT") continue;

                if (body.Variables.Count < 7)
                    throw new Exception("expected >= 7 locals, got " + body.Variables.Count);

                // local 6 is the device loop counter "i" in the original method
                Instruction sdkLoad = Instruction.Create(OpCodes.Ldsfld, pSdkField);
                Instruction devIndex = Instruction.Create(OpCodes.Ldloc, body.Variables[6]);
                Instruction callClass = Instruction.Create(OpCodes.Callvirt, getDeviceClass);
                Instruction constClass = Instruction.Create(OpCodes.Ldc_I4, CLASS_DEVICE_DISPLAY_ADAPTER);
                Instruction ceq = Instruction.Create(OpCodes.Ceq);

                il.InsertBefore(cur, sdkLoad);
                il.InsertBefore(cur, devIndex);
                il.InsertBefore(cur, callClass);
                il.InsertBefore(cur, constClass);
                il.InsertBefore(cur, ceq);

                // remove: ldloc.0; ldfld sensorname; callvirt ToLower; ldstr "gpu"; callvirt Contains
                il.Remove(ld);
                il.Remove(cur);
                il.Remove(next);
                il.Remove(next2);
                il.Remove(next3);

                patched = true;
                break;
            }

            if (!patched)
            {
                Console.Error.WriteLine("TEMP GPU filter not found");
                return 2;
            }

            module.Write(output);
            Console.WriteLine("Patched OK: " + output);
            return 0;
        }
    }
}
