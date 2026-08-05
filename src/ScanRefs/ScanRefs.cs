using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class ScanRefs
{
    static int Main(string[] args)
    {
        string[] wants = { "get_Width", "get_Height", "get_Left", "get_Top", "get_Bottom", "get_Location", "set_Location", "get_SelectedIndex", "set_SelectedIndex", "add_SelectedIndexChanged", "add_DropDown", "add_DropDownClosed", ".ctor" };
        var declTypes = new[] { "System.Windows.Forms.Control", "System.Windows.Forms.ComboBox", "System.Drawing.Point", "System.Windows.Forms.ListControl" };
        using (var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = new DefaultAssemblyResolver() }))
        {
            var found = new System.Collections.Generic.Dictionary<string, string>();
            foreach (var type in module.Types)
                foreach (var m in type.Methods)
                    if (m.HasBody)
                        foreach (var ins in m.Body.Instructions)
                        {
                            if (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Callvirt && ins.OpCode != OpCodes.Newobj) continue;
                            var mr = ins.Operand as MethodReference;
                            if (mr == null) continue;
                            if (!declTypes.Contains(mr.DeclaringType.FullName)) continue;
                            if (!wants.Contains(mr.Name)) continue;
                            string key = mr.DeclaringType.FullName + "::" + mr.Name + "(" + string.Join(",", mr.Parameters.Select(p => p.ParameterType.FullName)) + ")";
                            if (!found.ContainsKey(key))
                                found[key] = type.FullName + "." + m.Name;
                        }
            foreach (var kv in found.OrderBy(k => k.Key))
                Console.WriteLine(kv.Key + "  <-- " + kv.Value);
            foreach (var w in wants)
            {
                bool any = found.Keys.Any(k => k.Contains("::" + w));
                Console.WriteLine("MISSING: " + w + " = " + (any ? "no" : "YES"));
            }
        }
        return 0;
    }
}
