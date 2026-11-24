using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Unity.CompilationPipeline.Common.ILPostProcessing;

namespace EasyECS.CodeGen
{
	public sealed class ECSLoopPostProcessor : ILPostProcessor
	{
		public override ILPostProcessor GetInstance() => this;

		public override bool WillProcess(ICompiledAssembly input)
		{
			return !input.Defines.Contains("UNITY_EDITOR");
		}

		public override ILPostProcessResult Process(ICompiledAssembly input)
		{
			if (!WillProcess(input)) return null;
			using var resolver = new DefaultAssemblyResolver();
			var folders = input.References.Select(Path.GetDirectoryName).Distinct().ToArray();
			foreach (string dir in folders)
			{
				resolver.AddSearchDirectory(dir);
			}
			using var pe = new MemoryStream(input.InMemoryAssembly.PeData);
			using var pdb = new MemoryStream(input.InMemoryAssembly.PdbData ?? new byte[0]);
			using var assembly = AssemblyDefinition.ReadAssembly(pe, new ReaderParameters
			{
				AssemblyResolver = resolver, ReadSymbols = pdb.Length > 0, SymbolStream = pdb,
				SymbolReaderProvider = new PortablePdbReaderProvider()
			});
			ModuleDefinition module = assembly.MainModule;
			if (assembly.Name.HasPublicKey) return null;
			if (!module.Types.Any(isList) && !module.GetTypeReferences().Any(isList)) return null;

			var kernels = new TypeDefinition("EasyECS.Generated", "<AutoBurstLoops>",
				TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, module.TypeSystem.Object);
			if (module.GetType(kernels.FullName) != null) return null;
			string burstPath = input.References.FirstOrDefault(path => Path.GetFileName(path) == "Unity.Burst.dll");
			bool directCall = burstPath != null;
			if (!directCall) burstPath = folders.Select(dir => Path.Combine(dir, "Unity.Burst.dll")).FirstOrDefault(File.Exists);
			if (burstPath == null) return null;
			using var burst = AssemblyDefinition.ReadAssembly(burstPath);
			string enginePath = input.References.FirstOrDefault(path => Path.GetFileName(path) == "UnityEngine.CoreModule.dll") ??
				folders.Select(dir => Path.Combine(dir, "UnityEngine.CoreModule.dll")).FirstOrDefault(File.Exists);
			using var engine = enginePath == null ? null : AssemblyDefinition.ReadAssembly(enginePath);
			var parallel = input.Defines.Contains("UNITY_WEBGL") ? null : engine?.MainModule.GetType("Unity.Jobs.IJobParallelFor");
			var types = module.GetTypes().ToArray();
			module.Types.Add(kernels);
			System.Func<MethodDefinition, MethodReference> bind = null;
			var enabled = module.ImportReference(burst.MainModule.GetType("Unity.Burst.BurstCompiler").Methods.First(m => m.Name == "get_IsEnabled"));
			if (!directCall)
			{
				var callback = engine?.MainModule.GetType("AOT.MonoPInvokeCallbackAttribute")?.Methods.FirstOrDefault(m => m.IsConstructor && m.Parameters.Count == 1);
				if (callback == null) return null;
				bind = kernel => ECSBurstFunctionPointer.bind(module, kernel, burst.MainModule, callback);
			}
			foreach (TypeDefinition type in types)
			{
				foreach (MethodDefinition method in type.Methods)
				{
					if (!method.HasBody || !method.Body.Instructions.Any(i => i.Operand is MethodReference m &&
						m.Name == "get_Count" && isList(m.DeclaringType))) continue;
					method.Body.SimplifyMacros();
					foreach (Instruction end in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Blt).ToArray())
					{
						ECSBurstLoop.tryRewrite(method, end, kernels, bind, enabled, parallel);
					}
					method.Body.OptimizeMacros();
				}
			}
			if (kernels.Methods.Count == 0) return null;

			var compile = getConstructor(module, burst.MainModule, "Unity.Burst.BurstCompileAttribute");
			var noAlias = getConstructor(module, burst.MainModule, "Unity.Burst.NoAliasAttribute");
			var floatMode = burst.MainModule.GetType("Unity.Burst.FloatMode");
			var strict = new CustomAttributeArgument(module.ImportReference(floatMode), floatMode.Fields.First(f => f.Name == "Strict").Constant);
			kernels.CustomAttributes.Add(new CustomAttribute(compile));
			foreach (var target in kernels.Methods.Cast<ICustomAttributeProvider>().Concat(kernels.NestedTypes.Where(t => t.HasInterfaces)))
			{
				var attribute = new CustomAttribute(compile);
				attribute.Properties.Add(new CustomAttributeNamedArgument("FloatMode", strict));
				target.CustomAttributes.Add(attribute);
			}
			foreach (var parameter in kernels.Methods.SelectMany(m => m.Parameters).Where(p => p.ParameterType.IsPointer))
			{
				parameter.CustomAttributes.Add(new CustomAttribute(noAlias));
			}
			using var output = new MemoryStream();
			using var symbols = new MemoryStream();
			assembly.Write(output, new WriterParameters
			{
				WriteSymbols = pdb.Length > 0, SymbolStream = symbols, SymbolWriterProvider = new PortablePdbWriterProvider()
			});
			return new ILPostProcessResult(new InMemoryAssembly(output.ToArray(), symbols.ToArray()));
		}

		private static bool isList(TypeReference type) => type.Name.EndsWith("_ECSList", System.StringComparison.Ordinal);
		private static MethodReference getConstructor(ModuleDefinition module, ModuleDefinition source, string type)
		{
			return module.ImportReference(source.GetType(type).Methods.First(m => m.IsConstructor && !m.IsStatic && !m.HasParameters));
		}
	}
}
