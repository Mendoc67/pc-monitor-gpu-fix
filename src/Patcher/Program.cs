using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

/// <summary>
/// Patches a copy of "PC Monitor.exe".
///
/// Features (all on by default):
///  1. GPU temperature filter: accept any temperature sensor on a
///     DISPLAY_ADAPTER device (class 32) instead of only sensors whose name
///     contains "gpu"  -> fixes AMD cards that report Global/Hot Spot/Memory.
///  2. Fan RPM fill:  populate the (currently never-filled) FansRPM2 list so
///     the app's fan selection dropdown actually works.
///  3. GPU temp ordering: move the preferred sensor (Global by default) to
///     the front of ClsMain.GPUT so GPUT[0] (what the app displays) is the
///     edge temperature instead of the Memory junction sensor.
///
/// Usage:
///   Patcher <input.exe> <output.exe> [--sensor <Global|HotSpot|Memory|none>] [--no-fan] [--no-reorder]
///   Patcher --check <exe>
/// </summary>
class Patcher
{
    const int CLASS_DEVICE_DISPLAY_ADAPTER = 32;
    const int SENSOR_CLASS_FAN = 12288;

    static DefaultAssemblyResolver MakeResolver()
    {
        var resolver = new DefaultAssemblyResolver();
        string gac = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            @"Microsoft.NET\assembly\GAC_MSIL\System.Windows.Forms");
        if (Directory.Exists(gac))
        {
            foreach (var d in Directory.GetDirectories(gac)) resolver.AddSearchDirectory(d);
        }
        return resolver;
    }

    static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("usage:");
            Console.WriteLine("  Patcher <input.exe> <output.exe> [--sensor <Global|HotSpot|Memory|none>] [--no-fan] [--no-reorder]");
            Console.WriteLine("  Patcher --check <exe>");
            return 1;
        }

        if (args[0] == "--check")
        {
            if (args.Length < 2) return Main(new string[0]);
            return Check(args[1]);
        }

        if (args.Length < 2) return Main(new string[0]);

        string input = args[0];
        string output = args[1];
        string sensor = "Global";
        bool fanFix = true;
        bool reorder = true;

        for (int i = 2; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--sensor":
                    if (i + 1 < args.Length) sensor = args[++i];
                    break;
                case "--no-fan":
                    fanFix = false;
                    break;
                case "--no-reorder":
                    reorder = false;
                    break;
            }
        }

        try
        {
            using (ModuleDefinition module = ModuleDefinition.ReadModule(input, new ReaderParameters
            {
                ReadSymbols = false,
                InMemory = true,
                AssemblyResolver = MakeResolver()
            }))
            {
                var ctx = new Ctx(module);
                ctx.Locate();

                ctx.PatchGpuTempFilter();
                if (fanFix)
                {
                    ctx.PatchFanFill();
                    ctx.PatchVisibleFanCombo();
                    ctx.PatchShowCmbCall();
                }
                if (reorder && !string.Equals(sensor, "none", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.AddReorderHelper();
                    ctx.InjectReorderCall(sensor);
                }
                ctx.PatchResizeLayoutFix();

                ctx.FinalizeBody();
                module.Write(output);
            }
            Console.WriteLine("Patched OK: " + output);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex);
            return 3;
        }
    }

    static int Check(string exe)
    {
        try
        {
            using (ModuleDefinition module = ModuleDefinition.ReadModule(exe, new ReaderParameters { ReadSymbols = false, InMemory = true, AssemblyResolver = MakeResolver() }))
            {
                var ctx = new Ctx(module);
                ctx.Locate();

                bool classCheck = ctx.HasDeviceClassCheck();
                bool fanFill = ctx.HasFanFill();
                bool reorder = ctx.HasReorderHelper();
                bool visibleFan = ctx.HasVisibleFanCombo();
                bool showCmb = ctx.HasShowCmbCall();
                bool layoutFix = ctx.HasResizeLayoutFix();
                bool fanHandler = ctx.HasFanCmbHandler();

                Console.WriteLine("GPU_TEMP_CLASS_CHECK=" + (classCheck ? "YES" : "NO"));
                Console.WriteLine("FAN_RPM_FILL=" + (fanFill ? "YES" : "NO"));
                Console.WriteLine("GPU_TEMP_REORDER=" + (reorder ? "YES" : "NO"));
                Console.WriteLine("VISIBLE_FAN_COMBO=" + (visibleFan ? "YES" : "NO"));
                Console.WriteLine("FAN_CMB_POPULATE=" + (showCmb ? "YES" : "NO"));
                Console.WriteLine("RESIZE_LAYOUT_FIX=" + (layoutFix ? "YES" : "NO"));
                Console.WriteLine("FAN_CMB_HANDLER=" + (fanHandler ? "YES" : "NO"));
                return (classCheck && fanFill && reorder && visibleFan && showCmb && layoutFix && fanHandler) ? 0 : 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 2;
        }
    }

    sealed class Ctx
    {
        readonly ModuleDefinition _module;
        TypeDefinition _frmMain;
        TypeDefinition _clsMain;
        TypeDefinition _program;
        TypeDefinition _sdk;
        MethodDefinition _getPCParam;

        FieldReference _pSdkField;
        FieldReference _gputField;
        FieldReference _fansRpm2Field;
        FieldReference _cmbValue2Field;
        FieldReference _panel8Field;
        FieldReference _labValue1Field;
        FieldReference _labValue2Field;
        FieldReference _fansSelectIndexField;
        FieldReference _fansSelectNameField;
        FieldReference _iniPathField;
        FieldReference _devicenameField;
        FieldReference _sensornameField;
        FieldReference _sField;
        FieldReference _kvKeyField;

        MethodReference _getDeviceClass;
        MethodReference _kvCtor;
        MethodReference _listAdd;
        MethodReference _listGetCount;
        MethodReference _listGetItem;
        MethodReference _listRemoveAt;
        MethodReference _listInsert;
        MethodReference _stringConcat3;
        MethodReference _stringIndexOf;

        MethodReference _pointCtor;
        MethodReference _sizeCtor;
        MethodReference _setLocation;
        MethodReference _setSize;
        MethodReference _getControls;
        MethodReference _addControl;
        MethodReference _eventHandlerCtor;
        MethodReference _addSelectedIndexChanged;
        MethodReference _getSelectedIndex;
        MethodReference _ctrlGetText;
        MethodReference _writeString;
        MethodReference _ctrlGetWidth;
        MethodReference _ctrlGetHeight;
        MethodReference _ctrlGetLeft;
        MethodReference _ctrlGetBottom;
        TypeReference _eventArgsType;

        MethodDefinition _showCmb;
        MethodDefinition _fanCmbHandler;
        MethodDefinition _resize;

        public Ctx(ModuleDefinition module)
        {
            _module = module;
        }

        public void Locate()
        {
            _frmMain = _module.Types.First(t => t.FullName == "ComputereMonitor.frmMain");
            _clsMain = _module.Types.First(t => t.FullName == "ComputereMonitor.ClsMain");
            _program = _module.Types.First(t => t.FullName == "ComputereMonitor.Program");
            _sdk = _module.Types.First(t => t.FullName == "CPUIDSDK");

            _getPCParam = _frmMain.Methods.First(m => m.Name == "GetPCParam");
            _showCmb = _frmMain.Methods.First(m => m.Name == "ShowCmb");
            _resize = _frmMain.Methods.First(m => m.Name == "frmMain_Resize");

            _pSdkField = _program.Fields.First(f => f.Name == "pSDK");
            _gputField = _clsMain.Fields.First(f => f.Name == "GPUT");
            _fansRpm2Field = _clsMain.Fields.First(f => f.Name == "FansRPM2");
            _cmbValue2Field = _clsMain.Fields.First(f => f.Name == "cmbValue2");
            _panel8Field = _frmMain.Fields.First(f => f.Name == "panel8");
            _labValue1Field = _frmMain.Fields.First(f => f.Name == "lab_Value1");
            _labValue2Field = _frmMain.Fields.First(f => f.Name == "lab_Value2");
            _fansSelectIndexField = _frmMain.Fields.First(f => f.Name == "FansSelectIndex");
            _fansSelectNameField = _clsMain.Fields.First(f => f.Name == "FANSSelectName");
            _iniPathField = _clsMain.Fields.First(f => f.Name == "iniPath");
            _getDeviceClass = _sdk.Methods.First(m =>
                m.Name == "GetDeviceClass" && m.Parameters.Count == 1 &&
                m.Parameters[0].ParameterType.FullName == "System.Int32");

            var body = _getPCParam.Body;
            var instructions = body.Instructions;

            for (int idx = 0; idx < instructions.Count; idx++)
            {
                var ins = instructions[idx];
                if (ins.OpCode == OpCodes.Ldfld || ins.OpCode == OpCodes.Ldflda)
                {
                    var f = ins.Operand as FieldReference;
                    if (f == null) continue;
                    if (f.Name == "devicename" && _devicenameField == null) _devicenameField = f;
                    else if (f.Name == "sensorname" && _sensornameField == null) _sensornameField = f;
                    else if (f.Name == "s" && _sField == null) _sField = f;
                }
                else if (ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call)
                {
                    var m = ins.Operand as MethodReference;
                    if (m == null) continue;
                    switch (m.Name)
                    {
                        case "Concat" when _stringConcat3 == null && m.Parameters.Count == 3:
                            _stringConcat3 = m;
                            break;
                        case "Add" when _listAdd == null && m.DeclaringType.FullName.StartsWith("System.Collections.Generic.List`1<ComputereMonitor.KeyValue>"):
                            _listAdd = m;
                            break;
                        case "get_Count" when _listGetCount == null && m.DeclaringType.FullName.StartsWith("System.Collections.Generic.List`1<ComputereMonitor.KeyValue>"):
                            _listGetCount = m;
                            break;
                        case "get_Item" when _listGetItem == null && m.DeclaringType.FullName.StartsWith("System.Collections.Generic.List`1<ComputereMonitor.KeyValue>"):
                            _listGetItem = m;
                            break;
                    }
                }
                else if (ins.OpCode == OpCodes.Newobj)
                {
                    var m = ins.Operand as MethodReference;
                    if (m != null && m.Name == ".ctor" && m.DeclaringType.FullName == "ComputereMonitor.KeyValue")
                    {
                        _kvCtor = m;
                        _kvKeyField = m.DeclaringType.Resolve().Fields.First(f => f.Name == "Key");
                    }
                }
            }

            if (_devicenameField == null) throw new Exception("devicename field not found");
            if (_sensornameField == null) throw new Exception("sensorname field not found");
            if (_sField == null) throw new Exception("s field not found");
            if (_stringConcat3 == null) throw new Exception("String.Concat(3) not found");
            if (_listAdd == null) throw new Exception("List<KeyValue>.Add not found");
            if (_kvCtor == null) throw new Exception("KeyValue ctor not found");

            var listOfKv = _listAdd.DeclaringType;
            var kvType = _kvCtor.DeclaringType;
            _listGetCount = _listGetCount ?? MakeListMethod(listOfKv, "get_Count", _module.TypeSystem.Int32);
            _listGetItem = _listGetItem ?? MakeListMethod(listOfKv, "get_Item", kvType, _module.TypeSystem.Int32);
            _listRemoveAt = MakeListMethod(listOfKv, "RemoveAt", _module.TypeSystem.Void, _module.TypeSystem.Int32);

            var tParam = listOfKv.Resolve().GenericParameters[0];
            _listInsert = MakeListMethod(listOfKv, "Insert", _module.TypeSystem.Void, _module.TypeSystem.Int32, tParam);

            var mscorlibScope = _module.TypeSystem.String.Scope;
            var strCmp = new TypeReference("System", "StringComparison", _module, mscorlibScope) { IsValueType = true };
            _stringIndexOf = new MethodReference("IndexOf", _module.TypeSystem.Int32, _module.TypeSystem.String) { HasThis = true };
            _stringIndexOf.Parameters.Add(new ParameterDefinition(_module.TypeSystem.String));
            _stringIndexOf.Parameters.Add(new ParameterDefinition(strCmp));

            ResolveWinFormsRefs();
        }

        /// <summary>
        /// Locates WinForms method references. Everything possible is CLONED
        /// from the assembly's own IL (hand-built references do not bind at
        /// runtime, e.g. "Method not found: Control.get_Controls()"). The
        /// Control size/position getters (get_Width, get_Left, ...) are not
        /// used anywhere in the app, so those are imported from the resolved
        /// System.Windows.Forms 4.0 assembly instead.
        /// </summary>
        void ResolveWinFormsRefs()
        {
            var initMethod = _frmMain.Methods.First(m => m.Name == "InitializeComponent");

            _pointCtor = FindInitRef(initMethod, ".ctor", m => m.DeclaringType.FullName == "System.Drawing.Point");
            _sizeCtor = FindInitRef(initMethod, ".ctor", m => m.DeclaringType.FullName == "System.Drawing.Size");
            _setLocation = FindInitRef(initMethod, "set_Location", m => m.DeclaringType.FullName == "System.Windows.Forms.Control");
            _setSize = FindInitRef(initMethod, "set_Size", m => m.DeclaringType.FullName == "System.Windows.Forms.Control");
            _getControls = FindInitRef(initMethod, "get_Controls", m => m.DeclaringType.FullName == "System.Windows.Forms.Control");
            _addControl = FindInitRef(initMethod, "Add", m => m.DeclaringType.FullName == "System.Windows.Forms.Control/ControlCollection");
            _addSelectedIndexChanged = FindInitRef(initMethod, "add_SelectedIndexChanged", m => m.DeclaringType.FullName == "System.Windows.Forms.ComboBox");
            _eventHandlerCtor = FindInitRef(initMethod, ".ctor", m => m.DeclaringType.FullName == "System.EventHandler");

            if (_pointCtor == null || _sizeCtor == null || _setLocation == null || _setSize == null ||
                _getControls == null || _addControl == null || _addSelectedIndexChanged == null ||
                _eventHandlerCtor == null)
                throw new Exception("could not find WinForms method refs in InitializeComponent");

            var cmbShowModeSel = _frmMain.Methods.First(m => m.Name == "cmb_ShowMode_SelectedIndexChanged");
            _getSelectedIndex = cmbShowModeSel.Body.Instructions
                .Select(i => i.Operand as MethodReference)
                .First(m => m != null && m.Name == "get_SelectedIndex" &&
                    m.DeclaringType.FullName == "System.Windows.Forms.ListControl");
            _writeString = cmbShowModeSel.Body.Instructions
                .Select(i => i.Operand as MethodReference)
                .First(m => m != null && m.Name == "writeString" && m.DeclaringType.Name == "IniFunc");
            _eventArgsType = cmbShowModeSel.Parameters[1].ParameterType;

            var controlType = _setLocation.DeclaringType.Resolve();
            if (controlType == null) throw new Exception("cannot resolve System.Windows.Forms.Control");
            _ctrlGetWidth = ImportControlGetter(controlType, "Width");
            _ctrlGetHeight = ImportControlGetter(controlType, "Height");
            _ctrlGetLeft = ImportControlGetter(controlType, "Left");
            _ctrlGetBottom = ImportControlGetter(controlType, "Bottom");

            var comboType = _addSelectedIndexChanged.DeclaringType.Resolve();
            if (comboType == null) throw new Exception("cannot resolve System.Windows.Forms.ComboBox");
            var textProp = comboType.Properties.FirstOrDefault(p => p.Name == "Text");
            if (textProp == null || textProp.GetMethod == null)
                throw new Exception("System.Windows.Forms.ComboBox.get_Text property not found");
            _ctrlGetText = _module.ImportReference(textProp.GetMethod);
        }

        MethodReference ImportControlGetter(TypeDefinition controlType, string propName)
        {
            var prop = controlType.Properties.FirstOrDefault(p => p.Name == propName);
            if (prop == null || prop.GetMethod == null)
                throw new Exception("System.Windows.Forms.Control." + propName + " property not found");
            return _module.ImportReference(prop.GetMethod);
        }

        static MethodReference MakeListMethod(TypeReference declaring, string name, TypeReference ret, params TypeReference[] pars)
        {
            var m = new MethodReference(name, ret, declaring) { HasThis = true };
            foreach (var p in pars) m.Parameters.Add(new ParameterDefinition(p));
            return m;
        }

        static MethodReference FindInitRef(MethodDefinition init, string name, Func<MethodReference, bool> extra)
        {
            foreach (var ins in init.Body.Instructions)
            {
                if (ins.OpCode != OpCodes.Callvirt && ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Newobj) continue;
                var m = ins.Operand as MethodReference;
                if (m == null || m.Name != name) continue;
                if (extra != null && !extra(m)) continue;
                return m;
            }
            return null;
        }

        // ---- Feature 1: GPU temp filter becomes device-class based ----

        public void PatchGpuTempFilter()
        {
            var body = _getPCParam.Body;
            var il = body.GetILProcessor();
            var instructions = body.Instructions;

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
                if ((string)next2.Operand != "gpu") continue;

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

                Instruction sdkLoad = Instruction.Create(OpCodes.Ldsfld, _pSdkField);
                Instruction devIndex = Instruction.Create(OpCodes.Ldloc, body.Variables[6]);
                Instruction callClass = Instruction.Create(OpCodes.Callvirt, _getDeviceClass);
                Instruction constClass = Instruction.Create(OpCodes.Ldc_I4, CLASS_DEVICE_DISPLAY_ADAPTER);
                Instruction ceq = Instruction.Create(OpCodes.Ceq);

                il.InsertBefore(cur, sdkLoad);
                il.InsertBefore(cur, devIndex);
                il.InsertBefore(cur, callClass);
                il.InsertBefore(cur, constClass);
                il.InsertBefore(cur, ceq);

                il.Remove(ld);
                il.Remove(cur);
                il.Remove(next);
                il.Remove(next2);
                il.Remove(next3);
                return;
            }
            throw new Exception("GPU temperature filter not found (already patched?)");
        }

        // ---- Feature 2: populate FansRPM2 in the FAN (12288) sensor loop ----

        public void PatchFanFill()
        {
            var body = _getPCParam.Body;
            var il = body.GetILProcessor();
            var instructions = body.Instructions;

            for (int idx = 0; idx < instructions.Count - 1; idx++)
            {
                Instruction cur = instructions[idx];
                if (cur.OpCode != OpCodes.Ldc_I4 || (int)cur.Operand != SENSOR_CLASS_FAN) continue;
                Instruction call = instructions[idx + 1];
                if (call.OpCode != OpCodes.Callvirt) continue;
                MethodReference m = call.Operand as MethodReference;
                if (m == null || m.Name != "GetNumberOfSensors") continue;

                // this is the FAN section; scan forward until the next sensor class (61440)
                for (int k = idx; k < instructions.Count; k++)
                {
                    Instruction cand = instructions[k];
                    if (cand.OpCode == OpCodes.Ldc_I4 && k != idx && ((int)cand.Operand == 61440)) break;
                    if (cand.OpCode != OpCodes.Stfld) continue;
                    FieldReference f = cand.Operand as FieldReference;
                    if (f == null || f.Name != "s") continue;

                    Instruction prev = instructions[k - 1];
                    if (prev.OpCode != OpCodes.Call) continue;
                    MethodReference pm = prev.Operand as MethodReference;
                    if (pm == null || pm.Name != "ToString") continue;

                    // inject: FansRPM2.Add(new KeyValue(devicename + "_" + sensorname, s))
                    Instruction[] block =
                    {
                        Instruction.Create(OpCodes.Ldsfld, _fansRpm2Field),
                        Instruction.Create(OpCodes.Ldloc_0),
                        Instruction.Create(OpCodes.Ldfld, _devicenameField),
                        Instruction.Create(OpCodes.Ldstr, "_"),
                        Instruction.Create(OpCodes.Ldloc_0),
                        Instruction.Create(OpCodes.Ldfld, _sensornameField),
                        Instruction.Create(OpCodes.Call, _stringConcat3),
                        Instruction.Create(OpCodes.Ldloc_0),
                        Instruction.Create(OpCodes.Ldfld, _sField),
                        Instruction.Create(OpCodes.Newobj, _kvCtor),
                        Instruction.Create(OpCodes.Callvirt, _listAdd),
                    };
                    Instruction after = instructions[k + 1];
                    foreach (var ins in block) il.InsertBefore(after, ins);
                    return;
                }
            }
            throw new Exception("fan sensor loop not found");
        }

        // ---- Feature 2b: make the fan dropdown actually visible ----

        public void PatchVisibleFanCombo()
        {
            var ctor = _frmMain.Methods.First(m => m.IsConstructor && !m.IsStatic);
            var body = ctor.Body;
            var instructions = body.Instructions;

            int icIndex = -1;
            for (int idx = 0; idx < instructions.Count; idx++)
            {
                var ins = instructions[idx];
                if (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Callvirt) continue;
                var m = ins.Operand as MethodReference;
                if (m != null && m.Name == "InitializeComponent") { icIndex = idx; break; }
            }
            if (icIndex < 0) throw new Exception("InitializeComponent call not found in ctor");

            AddFanCmbHandler();

            Instruction[] block =
            {
                // cmbValue2.Location = new Point(lab_Value2.Left, lab_Value2.Bottom + 6);
                Instruction.Create(OpCodes.Ldsfld, _cmbValue2Field),
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _labValue2Field),
                Instruction.Create(OpCodes.Callvirt, _ctrlGetLeft),
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _labValue2Field),
                Instruction.Create(OpCodes.Callvirt, _ctrlGetBottom),
                Instruction.Create(OpCodes.Ldc_I4, 6),
                Instruction.Create(OpCodes.Add),
                Instruction.Create(OpCodes.Newobj, _pointCtor),
                Instruction.Create(OpCodes.Callvirt, _setLocation),

                // cmbValue2.Size = new Size(200, 23);
                Instruction.Create(OpCodes.Ldsfld, _cmbValue2Field),
                Instruction.Create(OpCodes.Ldc_I4, 200),
                Instruction.Create(OpCodes.Ldc_I4, 23),
                Instruction.Create(OpCodes.Newobj, _sizeCtor),
                Instruction.Create(OpCodes.Callvirt, _setSize),

                // panel8.Controls.Add(cmbValue2);
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _panel8Field),
                Instruction.Create(OpCodes.Callvirt, _getControls),
                Instruction.Create(OpCodes.Ldsfld, _cmbValue2Field),
                Instruction.Create(OpCodes.Callvirt, _addControl),

                // cmbValue2.SelectedIndexChanged += new EventHandler(FanCmb_SelectedIndexChanged);
                Instruction.Create(OpCodes.Ldsfld, _cmbValue2Field),
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldftn, _fanCmbHandler),
                Instruction.Create(OpCodes.Newobj, _eventHandlerCtor),
                Instruction.Create(OpCodes.Callvirt, _addSelectedIndexChanged),
            };

            var il = body.GetILProcessor();
            var after = instructions[icIndex + 1];
            foreach (var ins in block) il.InsertBefore(after, ins);

            body.SimplifyMacros();
            body.OptimizeMacros();
        }

        // ---- Feature 2c: keep FansSelectIndex in sync when the user picks a fan ----

        public void AddFanCmbHandler()
        {
            if (_fanCmbHandler != null) return;

            var handler = new MethodDefinition("FanCmb_SelectedIndexChanged",
                MethodAttributes.Private | MethodAttributes.HideBySig, _module.TypeSystem.Void);
            handler.Parameters.Add(new ParameterDefinition("sender", ParameterAttributes.None, _module.TypeSystem.Object));
            handler.Parameters.Add(new ParameterDefinition("e", ParameterAttributes.None, _eventArgsType));

            var body = new MethodBody(handler);
            handler.Body = body;
            body.InitLocals = true;
            body.MaxStackSize = 4;
            var il = body.GetILProcessor();
            // FansSelectIndex = ClsMain.cmbValue2.SelectedIndex;
            il.Append(Instruction.Create(OpCodes.Ldarg_0));
            il.Append(Instruction.Create(OpCodes.Ldsfld, _cmbValue2Field));
            il.Append(Instruction.Create(OpCodes.Callvirt, _getSelectedIndex));
            il.Append(Instruction.Create(OpCodes.Stfld, _fansSelectIndexField));

            // if (cmbValue2.SelectedIndex >= 0)  -- a "clear" sets it to -1; must not wipe the ini value
            var ret = Instruction.Create(OpCodes.Ret);
            il.Append(Instruction.Create(OpCodes.Ldsfld, _cmbValue2Field));
            il.Append(Instruction.Create(OpCodes.Callvirt, _getSelectedIndex));
            il.Append(Instruction.Create(OpCodes.Ldc_I4_0));
            var blt = Instruction.Create(OpCodes.Blt, ret);
            il.Append(blt);

            // ClsMain.FANSSelectName = ClsMain.cmbValue2.Text;
            il.Append(Instruction.Create(OpCodes.Ldsfld, _cmbValue2Field));
            il.Append(Instruction.Create(OpCodes.Callvirt, _ctrlGetText));
            il.Append(Instruction.Create(OpCodes.Stsfld, _fansSelectNameField));

            // IniFunc.writeString("system", "FANSSelectName", ClsMain.FANSSelectName, ClsMain.iniPath);
            il.Append(Instruction.Create(OpCodes.Ldstr, "system"));
            il.Append(Instruction.Create(OpCodes.Ldstr, "FANSSelectName"));
            il.Append(Instruction.Create(OpCodes.Ldsfld, _fansSelectNameField));
            il.Append(Instruction.Create(OpCodes.Ldsfld, _iniPathField));
            il.Append(Instruction.Create(OpCodes.Call, _writeString));

            il.Append(ret);

            _frmMain.Methods.Add(handler);
            _fanCmbHandler = handler;
        }

        // ---- Feature 2d: run the app's (never-called) ShowCmb so the combo is populated ----

        public void PatchShowCmbCall()
        {
            var body = _getPCParam.Body;
            var il = body.GetILProcessor();

            Instruction tryStart = body.ExceptionHandlers.Select(h => h.TryStart).FirstOrDefault();
            if (tryStart == null) throw new Exception("no try block found in GetPCParam");

            // this.ShowCmb();
            Instruction ld = Instruction.Create(OpCodes.Ldarg_0);
            Instruction call = Instruction.Create(OpCodes.Call, _showCmb);
            il.InsertBefore(tryStart, ld);
            il.InsertBefore(tryStart, call);
        }

        // ---- Feature 4: keep the value labels glued to the stretched skin ----

        public void PatchResizeLayoutFix()
        {
            var body = _resize.Body;
            var il = body.GetILProcessor();
            var first = body.Instructions[0];

            var locW = new VariableDefinition(_module.TypeSystem.Int32);
            var locH = new VariableDefinition(_module.TypeSystem.Int32);
            body.Variables.Add(locW);
            body.Variables.Add(locH);
            body.InitLocals = true;
            body.MaxStackSize = 8;

            Instruction[] block =
            {
                // int w = panel8.Width; int h = panel8.Height;
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _panel8Field),
                Instruction.Create(OpCodes.Callvirt, _ctrlGetWidth),
                Instruction.Create(OpCodes.Stloc, locW),
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _panel8Field),
                Instruction.Create(OpCodes.Callvirt, _ctrlGetHeight),
                Instruction.Create(OpCodes.Stloc, locH),

                // lab_Value1.Location = new Point(375 * w / 722, 339 * h / 685);
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _labValue1Field),
                Instruction.Create(OpCodes.Ldc_I4, 375),
                Instruction.Create(OpCodes.Ldloc, locW),
                Instruction.Create(OpCodes.Mul),
                Instruction.Create(OpCodes.Ldc_I4, 722),
                Instruction.Create(OpCodes.Div),
                Instruction.Create(OpCodes.Ldc_I4, 339),
                Instruction.Create(OpCodes.Ldloc, locH),
                Instruction.Create(OpCodes.Mul),
                Instruction.Create(OpCodes.Ldc_I4, 685),
                Instruction.Create(OpCodes.Div),
                Instruction.Create(OpCodes.Newobj, _pointCtor),
                Instruction.Create(OpCodes.Callvirt, _setLocation),

                // lab_Value2.Location = new Point(375 * w / 722, 527 * h / 685);
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _labValue2Field),
                Instruction.Create(OpCodes.Ldc_I4, 375),
                Instruction.Create(OpCodes.Ldloc, locW),
                Instruction.Create(OpCodes.Mul),
                Instruction.Create(OpCodes.Ldc_I4, 722),
                Instruction.Create(OpCodes.Div),
                Instruction.Create(OpCodes.Ldc_I4, 527),
                Instruction.Create(OpCodes.Ldloc, locH),
                Instruction.Create(OpCodes.Mul),
                Instruction.Create(OpCodes.Ldc_I4, 685),
                Instruction.Create(OpCodes.Div),
                Instruction.Create(OpCodes.Newobj, _pointCtor),
                Instruction.Create(OpCodes.Callvirt, _setLocation),

                // cmbValue2.Location = new Point(lab_Value2.Left, lab_Value2.Bottom + 6);
                Instruction.Create(OpCodes.Ldsfld, _cmbValue2Field),
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _labValue2Field),
                Instruction.Create(OpCodes.Callvirt, _ctrlGetLeft),
                Instruction.Create(OpCodes.Ldarg_0),
                Instruction.Create(OpCodes.Ldfld, _labValue2Field),
                Instruction.Create(OpCodes.Callvirt, _ctrlGetBottom),
                Instruction.Create(OpCodes.Ldc_I4, 6),
                Instruction.Create(OpCodes.Add),
                Instruction.Create(OpCodes.Newobj, _pointCtor),
                Instruction.Create(OpCodes.Callvirt, _setLocation),
            };

            foreach (var ins in block) il.InsertBefore(first, ins);

            body.SimplifyMacros();
            body.OptimizeMacros();
        }

        // ---- Feature 3: reorder GPUT so the preferred sensor drives the display ----

        public void AddReorderHelper()
        {
            if (_frmMain.Methods.Any(m => m.Name == "ReorderGPUTemp")) return;

            var helper = new MethodDefinition("ReorderGPUTemp",
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
                _module.TypeSystem.Void);
            helper.Parameters.Add(new ParameterDefinition("preferred", ParameterAttributes.None, _module.TypeSystem.String));

            var body = new MethodBody(helper);
            helper.Body = body;
            body.InitLocals = true;
            body.MaxStackSize = 5;

            var locI = new VariableDefinition(_module.TypeSystem.Int32);
            var locItem = new VariableDefinition(_kvCtor.DeclaringType);
            body.Variables.Add(locI);
            body.Variables.Add(locItem);

            var il = body.GetILProcessor();

            Instruction lHave = Instruction.Create(OpCodes.Nop);
            Instruction lTop = Instruction.Create(OpCodes.Nop);
            Instruction lNext = Instruction.Create(OpCodes.Nop);
            Instruction lCond = Instruction.Create(OpCodes.Nop);

            // if (GPUT == null) return;
            il.Append(Instruction.Create(OpCodes.Ldsfld, _gputField));
            il.Append(Instruction.Create(OpCodes.Brtrue, lHave));
            il.Append(Instruction.Create(OpCodes.Ret));

            // int i = 0;
            il.Append(lHave);
            il.Append(Instruction.Create(OpCodes.Ldc_I4_0));
            il.Append(Instruction.Create(OpCodes.Stloc, locI));
            il.Append(Instruction.Create(OpCodes.Br, lCond));

            // loop top: match Key.IndexOf(preferred, OrdinalIgnoreCase) >= 0
            il.Append(lTop);
            il.Append(Instruction.Create(OpCodes.Ldsfld, _gputField));
            il.Append(Instruction.Create(OpCodes.Ldloc, locI));
            il.Append(Instruction.Create(OpCodes.Callvirt, _listGetItem));
            il.Append(Instruction.Create(OpCodes.Ldfld, _kvKeyField));
            il.Append(Instruction.Create(OpCodes.Ldarg_0));
            il.Append(Instruction.Create(OpCodes.Ldc_I4_S, (sbyte)5)); // StringComparison.OrdinalIgnoreCase
            il.Append(Instruction.Create(OpCodes.Callvirt, _stringIndexOf));
            il.Append(Instruction.Create(OpCodes.Ldc_I4_0));
            il.Append(Instruction.Create(OpCodes.Blt, lNext));

            // item = GPUT[i]; GPUT.RemoveAt(i); GPUT.Insert(0, item); return;
            il.Append(Instruction.Create(OpCodes.Ldsfld, _gputField));
            il.Append(Instruction.Create(OpCodes.Ldloc, locI));
            il.Append(Instruction.Create(OpCodes.Callvirt, _listGetItem));
            il.Append(Instruction.Create(OpCodes.Stloc, locItem));
            il.Append(Instruction.Create(OpCodes.Ldsfld, _gputField));
            il.Append(Instruction.Create(OpCodes.Ldloc, locI));
            il.Append(Instruction.Create(OpCodes.Callvirt, _listRemoveAt));
            il.Append(Instruction.Create(OpCodes.Ldsfld, _gputField));
            il.Append(Instruction.Create(OpCodes.Ldc_I4_0));
            il.Append(Instruction.Create(OpCodes.Ldloc, locItem));
            il.Append(Instruction.Create(OpCodes.Callvirt, _listInsert));
            il.Append(Instruction.Create(OpCodes.Ret));

            // i++;
            il.Append(lNext);
            il.Append(Instruction.Create(OpCodes.Ldloc, locI));
            il.Append(Instruction.Create(OpCodes.Ldc_I4_1));
            il.Append(Instruction.Create(OpCodes.Add));
            il.Append(Instruction.Create(OpCodes.Stloc, locI));

            // while (i < GPUT.Count)
            il.Append(lCond);
            il.Append(Instruction.Create(OpCodes.Ldloc, locI));
            il.Append(Instruction.Create(OpCodes.Ldsfld, _gputField));
            il.Append(Instruction.Create(OpCodes.Callvirt, _listGetCount));
            il.Append(Instruction.Create(OpCodes.Blt, lTop));
            il.Append(Instruction.Create(OpCodes.Ret));

            _frmMain.Methods.Add(helper);
            _reorderHelper = helper;
        }

        MethodDefinition _reorderHelper;

        public void InjectReorderCall(string sensor)
        {
            var body = _getPCParam.Body;
            var il = body.GetILProcessor();

            Instruction tryStart = body.ExceptionHandlers.Select(h => h.TryStart).FirstOrDefault();
            if (tryStart == null) throw new Exception("no try block found in GetPCParam");

            Instruction ldstr = Instruction.Create(OpCodes.Ldstr, sensor);
            Instruction call = Instruction.Create(OpCodes.Call, _reorderHelper);
            il.InsertBefore(tryStart, ldstr);
            il.InsertBefore(tryStart, call);
        }

        // ---- Branch/offset safety: expand then re-shrink macros after edits ----

        public void FinalizeBody()
        {
            var body = _getPCParam.Body;
            body.SimplifyMacros();
            body.OptimizeMacros();
        }

        // ---- Check mode ----

        public bool HasDeviceClassCheck()
        {
            var instructions = _getPCParam.Body.Instructions;
            for (int idx = 0; idx < instructions.Count - 2; idx++)
            {
                var a = instructions[idx];
                if (a.OpCode != OpCodes.Callvirt) continue;
                var m = a.Operand as MethodReference;
                if (m == null || m.Name != "GetDeviceClass") continue;
                var b = instructions[idx + 1];
                bool classConst = (b.OpCode == OpCodes.Ldc_I4 && (int)b.Operand == CLASS_DEVICE_DISPLAY_ADAPTER)
                    || (b.OpCode == OpCodes.Ldc_I4_S && (sbyte)b.Operand == CLASS_DEVICE_DISPLAY_ADAPTER);
                if (!classConst) continue;
                var c = instructions[idx + 2];
                if (c.OpCode == OpCodes.Ceq) return true;
            }
            return false;
        }

        public bool HasFanFill()
        {
            return _getPCParam.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Ldsfld && (i.Operand as FieldReference)?.Name == "FansRPM2");
        }

        public bool HasVisibleFanCombo()
        {
            var ctor = _frmMain.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic);
            if (ctor == null) return false;
            return ctor.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Ldsfld && (i.Operand as FieldReference)?.Name == "cmbValue2");
        }

        public bool HasShowCmbCall()
        {
            return _getPCParam.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Call && (i.Operand as MethodReference)?.Name == "ShowCmb");
        }

        public bool HasResizeLayoutFix()
        {
            return _resize.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Ldc_I4 && (int)i.Operand == 722);
        }

        public bool HasFanCmbHandler()
        {
            bool hasMethod = _frmMain.Methods.Any(m => m.Name == "FanCmb_SelectedIndexChanged");
            var ctor = _frmMain.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic);
            bool wired = ctor != null && ctor.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Callvirt && (i.Operand as MethodReference)?.Name == "add_SelectedIndexChanged");
            return hasMethod && wired;
        }

        public bool HasReorderHelper()
        {
            bool helperExists = _frmMain.Methods.Any(m => m.Name == "ReorderGPUTemp");
            bool callInjected = _getPCParam.Body.Instructions.Any(i =>
                i.OpCode == OpCodes.Call && (i.Operand as MethodReference)?.Name == "ReorderGPUTemp");
            return helperExists && callInjected;
        }
    }
}
