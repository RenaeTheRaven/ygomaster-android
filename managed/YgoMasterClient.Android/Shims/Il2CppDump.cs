using System;
using System.IO;
using System.Linq;
using System.Text;
using IL2CPP;

namespace YgoMasterClient
{
    /// <summary>
    /// Research aid: writes every il2cpp class (fields with offsets, methods with RVAs) to
    /// Data/il2cpp-dump.txt. Runs only when Data/dump-il2cpp.flag exists, and deletes the flag.
    /// </summary>
    static unsafe class Il2CppDump
    {
        public static void RunIfRequested()
        {
            string flag = Path.Combine(Program.DataDir, "dump-il2cpp.flag");
            if (!File.Exists(flag))
            {
                return;
            }
            File.Delete(flag);
            long baseAddr = (long)PInvoke.GameModuleBaseAddress;
            string outPath = Path.Combine(Program.DataDir, "il2cpp-dump.txt");
            int classes = 0;
            using (StreamWriter w = new StreamWriter(outPath, false, new UTF8Encoding(false)))
            {
                w.WriteLine("// libil2cpp base 0x" + baseAddr.ToString("X"));
                foreach (IL2Assembly asm in Assembler.GetAssemblies())
                {
                    w.WriteLine("// assembly " + asm.Name);
                    IL2Class[] list;
                    try { list = asm.GetClasses(); } catch (Exception e) { w.WriteLine("// classes failed: " + e.Message); continue; }
                    foreach (IL2Class c in list)
                    {
                        try { DumpClass(w, c, baseAddr, ""); classes++; }
                        catch (Exception e) { w.WriteLine("// class failed: " + e.Message); }
                    }
                }
            }
            Console.WriteLine("[Android] il2cpp dump: " + classes + " classes -> " + outPath);
        }

        static void DumpClass(StreamWriter w, IL2Class c, long baseAddr, string indent)
        {
            IL2Class parent = null;
            try { parent = c.BaseType; } catch { }
            w.WriteLine(indent + "class " + c.FullNameEx + (parent != null && parent.ptr != IntPtr.Zero ? " : " + parent.FullNameEx : "") + (c.IsEnum ? " (enum)" : ""));
            foreach (IL2Field f in c.GetFields())
            {
                string type = "?";
                try { type = f.ReturnType.Name; } catch { }
                w.WriteLine(indent + "  " + (f.IsStatic ? "static " : "") + type + " " + f.Name + " // 0x" + f.Token.ToString("X"));
            }
            foreach (IL2Method m in c.GetMethods())
            {
                long ptr = (long)*(IntPtr*)m.ptr;
                string rva = ptr == 0 ? "0" : "0x" + (ptr - baseAddr).ToString("X");
                string ret = "?", args = "";
                try { ret = m.ReturnType.Name; } catch { }
                try { args = string.Join(", ", m.GetParameters().Select(p => p.Type.Name + " " + p.Name)); } catch { }
                w.WriteLine(indent + "  " + (m.IsStatic ? "static " : "") + ret + " " + m.Name + "(" + args + ") // RVA " + rva);
            }
            foreach (IL2Class n in c.GetNestedTypes())
            {
                DumpClass(w, n, baseAddr, indent + "  ");
            }
        }
    }
}
