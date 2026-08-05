using System;
using System.Linq;
using Mono.Cecil;

class ImpRef2
{
    static int Main(string[] args)
    {
        using (var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = new DefaultAssemblyResolver() }))
        {
            var tr = module.Types.First(t => t.FullName == "ComputereMonitor.frmMain");
            var ctor = tr.Methods.First(m => m.IsConstructor && !m.IsStatic);
            var setLoc = ctor.Body.Instructions
                .Select(i => i.Operand as MethodReference)
                .First(m => m != null && m.Name == "set_Location" && m.DeclaringType.FullName == "System.Windows.Forms.Control");
            try
            {
                var controlTypeDef = setLoc.DeclaringType.Resolve();
                Console.WriteLine("Resolved Control without GAC dirs: " + (controlTypeDef != null));
                foreach (var name in new[] { "get_Width", "get_Height", "get_Left", "get_Bottom" })
                {
                    var prop = controlTypeDef.Properties.FirstOrDefault(p => p.Name == name.Substring(4));
                    var imp = module.ImportReference(prop.GetMethod);
                    Console.WriteLine(name + ": imported OK, scope=" + imp.DeclaringType.Scope);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("RESOLVE FAILED: " + ex.Message);
            }
        }
        return 0;
    }
}
