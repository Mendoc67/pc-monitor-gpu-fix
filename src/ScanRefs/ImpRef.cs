using System;
using System.Linq;
using Mono.Cecil;

class ImpRef
{
    static int Main(string[] args)
    {
        var resolver = new DefaultAssemblyResolver();
        var gac = @"C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Windows.Forms";
        if (System.IO.Directory.Exists(gac))
            foreach (var d in System.IO.Directory.GetDirectories(gac)) resolver.AddSearchDirectory(d);
        using (var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = resolver }))
        {
            var tr = module.Types.First(t => t.FullName == "ComputereMonitor.frmMain");
            // find any TypeReference pointing at System.Windows.Forms.Control
            var ctor = tr.Methods.First(m => m.IsConstructor && !m.IsStatic);
            var setLoc = ctor.Body.Instructions
                .Select(i => i.Operand as MethodReference)
                .First(m => m != null && m.Name == "set_Location" && m.DeclaringType.FullName == "System.Windows.Forms.Control");
            Console.WriteLine("set_Location scope: " + setLoc.DeclaringType.Scope);
            Console.WriteLine("set_Location decl:  " + setLoc.DeclaringType.FullName);
            try
            {
                var controlTypeDef = setLoc.DeclaringType.Resolve();
                Console.WriteLine("Resolved Control: " + (controlTypeDef != null));
                foreach (var name in new[] { "get_Width", "get_Height", "get_Left", "get_Bottom" })
                {
                    var md = controlTypeDef.Properties.FirstOrDefault(p => p.Name == name.Substring(4));
                    if (md == null) { Console.WriteLine(name + ": PROPERTY NOT FOUND"); continue; }
                    var getter = md.GetMethod;
                    var imp = module.ImportReference(getter);
                    Console.WriteLine(name + ": imported OK, decl=" + imp.DeclaringType.FullName + " scope=" + imp.DeclaringType.Scope);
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
