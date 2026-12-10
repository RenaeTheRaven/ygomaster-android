using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;

namespace YgoMasterClient
{
    /// <summary>
    /// Native entry points for managed callbacks that il2cpp calls (delegates made by DelegateHelper).
    ///
    /// Upstream hands il2cpp the raw JIT code (MethodHandle.GetFunctionPointer). That works on .NET
    /// Framework, but under Mono coop suspend the thread then runs managed code while still marked as
    /// "in native code", and the first P/Invoke inside the callback aborts:
    ///   "Cannot transition thread ... from STATE_BLOCKING with DO_BLOCKING".
    /// Marshal.GetFunctionPointerForDelegate goes through Mono's native-to-managed wrapper, which does
    /// the transition. Generic delegates (Action&lt;IntPtr, int&gt;) cannot be marshaled, so an equivalent
    /// non-generic delegate type is emitted per signature.
    /// </summary>
    static class NativeCallable
    {
        static readonly object locker = new object();
        static readonly Dictionary<string, Type> delegateTypes = new Dictionary<string, Type>();
        static readonly Dictionary<Delegate, IntPtr> pointers = new Dictionary<Delegate, IntPtr>();
        static readonly List<Delegate> keepAlive = new List<Delegate>();
        static ModuleBuilder module;

        public static IntPtr Get(Delegate function)
        {
            lock (locker)
            {
                IntPtr ptr;
                if (pointers.TryGetValue(function, out ptr))
                {
                    return ptr;
                }
                MethodInfo method = function.Method;
                Type[] parameters = method.GetParameters().Select(x => x.ParameterType).ToArray();
                string key = method.ReturnType.FullName + "(" + string.Join(",", parameters.Select(x => x.FullName)) + ")";
                Type delegateType;
                if (!delegateTypes.TryGetValue(key, out delegateType))
                {
                    delegateType = delegateTypes[key] = MakeDelegateType(method.ReturnType, parameters);
                }
                Delegate callable = function.Target == null ?
                    Delegate.CreateDelegate(delegateType, method) :
                    Delegate.CreateDelegate(delegateType, function.Target, method);
                keepAlive.Add(callable);
                ptr = pointers[function] = Marshal.GetFunctionPointerForDelegate(callable);
                return ptr;
            }
        }

        static Type MakeDelegateType(Type returnType, Type[] parameters)
        {
            if (module == null)
            {
                module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("YgoMasterNativeCallables"),
                    AssemblyBuilderAccess.Run).DefineDynamicModule("NativeCallables");
            }
            TypeBuilder type = module.DefineType("NativeCallable" + delegateTypes.Count,
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.AutoClass, typeof(MulticastDelegate));
            type.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(UnmanagedFunctionPointerAttribute).GetConstructor(new[] { typeof(CallingConvention) }),
                new object[] { CallingConvention.Cdecl }));

            ConstructorBuilder ctor = type.DefineConstructor(
                MethodAttributes.RTSpecialName | MethodAttributes.SpecialName | MethodAttributes.HideBySig | MethodAttributes.Public,
                CallingConventions.Standard, new[] { typeof(object), typeof(IntPtr) });
            ctor.SetImplementationFlags(MethodImplAttributes.Runtime | MethodImplAttributes.Managed);

            MethodBuilder invoke = type.DefineMethod("Invoke",
                MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual,
                returnType, parameters);
            invoke.SetImplementationFlags(MethodImplAttributes.Runtime | MethodImplAttributes.Managed);

            // il2cpp bools are 1 byte
            CustomAttributeBuilder marshalU1 = new CustomAttributeBuilder(
                typeof(MarshalAsAttribute).GetConstructor(new[] { typeof(UnmanagedType) }), new object[] { UnmanagedType.U1 });
            if (returnType == typeof(bool))
            {
                invoke.DefineParameter(0, ParameterAttributes.Retval | ParameterAttributes.HasFieldMarshal, null).SetCustomAttribute(marshalU1);
            }
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i] == typeof(bool))
                {
                    invoke.DefineParameter(i + 1, ParameterAttributes.HasFieldMarshal, null).SetCustomAttribute(marshalU1);
                }
            }
            return type.CreateType();
        }
    }
}
