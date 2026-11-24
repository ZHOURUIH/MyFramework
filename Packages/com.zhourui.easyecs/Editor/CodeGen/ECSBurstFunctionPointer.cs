using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace EasyECS.CodeGen
{
	// Unity's direct-call postprocessor only visits asmdefs that explicitly reference Unity.Burst.
	// Bind the same AOT kernel through Burst's public function pointer API for other game asmdefs.
	internal static class ECSBurstFunctionPointer
	{
		internal static MethodReference bind(ModuleDefinition module, MethodDefinition kernel, ModuleDefinition burst, MethodDefinition callbackCtor)
		{
			var core = module.TypeSystem.Object.Scope;
			var cache = new TypeDefinition("", kernel.Name + "Cache", TypeAttributes.NestedAssembly | TypeAttributes.Abstract |
				TypeAttributes.Sealed, module.TypeSystem.Object);
			kernel.DeclaringType.NestedTypes.Add(cache);
			var signature = new TypeDefinition("", "Callback", TypeAttributes.NestedPublic | TypeAttributes.Sealed,
				new TypeReference("System", "MulticastDelegate", module, core));
			cache.NestedTypes.Add(signature);
			var ctor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
				MethodAttributes.RTSpecialName, module.TypeSystem.Void) { ImplAttributes = MethodImplAttributes.Runtime };
			ctor.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
			ctor.Parameters.Add(new ParameterDefinition(module.TypeSystem.IntPtr));
			signature.Methods.Add(ctor);
			var invoke = new MethodDefinition("Invoke", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot |
				MethodAttributes.HideBySig, module.TypeSystem.Void) { ImplAttributes = MethodImplAttributes.Runtime };
			foreach (var p in kernel.Parameters) invoke.Parameters.Add(new ParameterDefinition(p.ParameterType));
			signature.Methods.Add(invoke);

			var convention = new TypeReference("System.Runtime.InteropServices", "CallingConvention", module, core, true);
			var unmanaged = new MethodReference(".ctor", module.TypeSystem.Void,
				new TypeReference("System.Runtime.InteropServices", "UnmanagedFunctionPointerAttribute", module, core)) { HasThis = true };
			unmanaged.Parameters.Add(new ParameterDefinition(convention));
			var cdecl = new CustomAttribute(unmanaged);
			cdecl.ConstructorArguments.Add(new CustomAttributeArgument(convention, (int)System.Runtime.InteropServices.CallingConvention.Cdecl));
			signature.CustomAttributes.Add(cdecl);
			var callback = new CustomAttribute(module.ImportReference(callbackCtor));
			callback.ConstructorArguments.Add(new CustomAttributeArgument(module.ImportReference(callbackCtor.Parameters[0].ParameterType), signature));
			kernel.CustomAttributes.Add(callback);

			var pointer = new FieldDefinition("Pointer", FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.InitOnly, module.TypeSystem.IntPtr);
			cache.Fields.Add(pointer);
			var init = new MethodDefinition(".cctor", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.SpecialName |
				MethodAttributes.RTSpecialName, module.TypeSystem.Void);
			cache.Methods.Add(init);
			var compile = new GenericInstanceMethod(module.ImportReference(burst.GetType("Unity.Burst.BurstCompiler").Methods.First(m => m.Name == "CompileFunctionPointer")));
			compile.GenericArguments.Add(signature);
			var result = new GenericInstanceType(module.ImportReference(burst.GetType("Unity.Burst.FunctionPointer`1")));
			result.GenericArguments.Add(signature);
			var value = new VariableDefinition(result);
			init.Body.Variables.Add(value);
			var il = init.Body.GetILProcessor();
			il.Emit(OpCodes.Ldnull);
			il.Emit(OpCodes.Ldftn, kernel);
			il.Emit(OpCodes.Newobj, ctor);
			il.Emit(OpCodes.Call, compile);
			il.Emit(OpCodes.Stloc, value);
			il.Emit(OpCodes.Ldloca, value);
			il.Emit(OpCodes.Call, new MethodReference("get_Value", module.TypeSystem.IntPtr, result) { HasThis = true });
			il.Emit(OpCodes.Stsfld, pointer);
			il.Emit(OpCodes.Ret);

			var call = new MethodDefinition("Run", MethodAttributes.Assembly | MethodAttributes.Static, module.TypeSystem.Void);
			cache.Methods.Add(call);
			il = call.Body.GetILProcessor();
			var site = new CallSite(module.TypeSystem.Void) { CallingConvention = MethodCallingConvention.C };
			foreach (var p in kernel.Parameters)
			{
				var arg = new ParameterDefinition(p.ParameterType);
				call.Parameters.Add(arg);
				site.Parameters.Add(new ParameterDefinition(p.ParameterType));
				il.Emit(OpCodes.Ldarg, arg);
			}
			il.Emit(OpCodes.Ldsfld, pointer);
			il.Emit(OpCodes.Calli, site);
			il.Emit(OpCodes.Ret);
			return call;
		}
	}
}
