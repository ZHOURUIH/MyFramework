using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace EasyECS.CodeGen
{
	internal static class ECSBurstParallel
	{
		private const int MIN_LIGHT_LOOP_ROWS = 393216;
		private const int MIN_WIDE_LOOP_ROWS = 262144;
		internal static void emitDispatch(MethodDefinition kernel, TypeDefinition parallel, VariableDefinition owner, VariableDefinition view,
			VariableDefinition count, VariableDefinition index, List<object> inputs, Action<Instruction> emit, Instruction single, Instruction done)
		{
			var module = kernel.Module;
			var list = owner.VariableType.Resolve();
			var schedule = list.Methods.FirstOrDefault(m => m.Name == "ScheduleBurstChunk" && m.HasGenericParameters && m.Parameters.Count == 2);
			var complete = list.Methods.FirstOrDefault(m => m.Name == "CompleteBurstJobs" && !m.HasParameters);
			var range = view.VariableType.Resolve().Methods.FirstOrDefault(m => m.Name == "GetChunkRange" && m.Parameters.Count == 4);
			var runtime = list.CustomAttributes.First(a => a.AttributeType.FullName == "EasyECS.ECSGeneratedForAttribute").AttributeType.Resolve().Module;
			var choose = runtime.GetType("EasyECS.EasyECSJobUtility")?.Methods.FirstOrDefault(m => m.Name == "calculateAutoChunkSize");
			if (schedule == null || complete == null || range == null || choose == null) return;

			// Burst must distinguish job layouts from different game assemblies, even when both contain Loop0.
			string assemblyID = BitConverter.ToString(System.Text.Encoding.UTF8.GetBytes(module.Assembly.Name.Name)).Replace("-", "");
			var job = new TypeDefinition("", kernel.Name + "Job_" + assemblyID, TypeAttributes.NestedAssembly | TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
				new TypeReference("System", "ValueType", module, module.TypeSystem.Object.Scope));
			kernel.DeclaringType.NestedTypes.Add(job);
			job.Interfaces.Add(new InterfaceImplementation(module.ImportReference(parallel)));
			FieldDefinition addField(string name, TypeReference type)
			{
				var field = new FieldDefinition(name, FieldAttributes.Assembly, module.ImportReference(type));
				job.Fields.Add(field);
				return field;
			}
			var data = addField("View", view.VariableType);
			var size = addField("ChunkSize", module.TypeSystem.Int32);
			var execute = new MethodDefinition("Execute", MethodAttributes.Public | MethodAttributes.Final | MethodAttributes.Virtual |
				MethodAttributes.NewSlot | MethodAttributes.HideBySig, module.TypeSystem.Void);
			job.Methods.Add(execute);
			execute.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
			var start = new VariableDefinition(module.TypeSystem.Int32);
			var length = new VariableDefinition(module.TypeSystem.Int32);
			execute.Body.Variables.Add(start);
			execute.Body.Variables.Add(length);
			var il = execute.Body.GetILProcessor();
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldflda, data);
			il.Emit(OpCodes.Ldarg_1);
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Ldfld, size);
			il.Emit(OpCodes.Ldloca, start);
			il.Emit(OpCodes.Ldloca, length);
			il.Emit(OpCodes.Call, module.ImportReference(range));
			il.Emit(OpCodes.Ldloc, length);

			int columns = inputs.Count(input => input is FieldDefinition);
			emit(Instruction.Create(OpCodes.Ldloc, count));
			emit(Instruction.Create(OpCodes.Ldc_I4, columns <= 2 ? MIN_LIGHT_LOOP_ROWS : MIN_WIDE_LOOP_ROWS));
			emit(Instruction.Create(OpCodes.Blt, single));
			emit(Instruction.Create(OpCodes.Ldloc, owner));
			emit(Instruction.Create(OpCodes.Ldloca, view));
			emit(Instruction.Create(OpCodes.Ldloc, count));
			// Keep the Job frame and its runtime metadata out of the small-loop path.
			var run = new MethodDefinition("TryRun", MethodAttributes.Assembly | MethodAttributes.Static, module.TypeSystem.Boolean)
				{ ImplAttributes = MethodImplAttributes.NoInlining };
			job.Methods.Add(run);
			run.Parameters.Add(new ParameterDefinition(owner.VariableType));
			run.Parameters.Add(new ParameterDefinition(new ByReferenceType(view.VariableType)));
			run.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));
			var chunk = new VariableDefinition(module.TypeSystem.Int32);
			var instance = new VariableDefinition(job);
			run.Body.Variables.Add(chunk);
			run.Body.Variables.Add(instance);
			var dispatch = run.Body.GetILProcessor();
			var prepare = Instruction.Create(OpCodes.Ldloca, instance);
			dispatch.Emit(OpCodes.Ldarg_2);
			dispatch.Emit(columns == 1 ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
			dispatch.Emit(OpCodes.Call, module.ImportReference(choose));
			dispatch.Emit(OpCodes.Stloc, chunk);
			dispatch.Emit(OpCodes.Ldloc, chunk);
			dispatch.Emit(OpCodes.Brtrue, prepare);
			dispatch.Emit(OpCodes.Ldc_I4_0);
			dispatch.Emit(OpCodes.Ret);
			dispatch.Append(prepare);
			dispatch.Emit(OpCodes.Ldarg_1);
			dispatch.Emit(OpCodes.Ldobj, view.VariableType);
			dispatch.Emit(OpCodes.Stfld, data);
			dispatch.Emit(OpCodes.Ldloca, instance);
			dispatch.Emit(OpCodes.Ldloc, chunk);
			dispatch.Emit(OpCodes.Stfld, size);
			foreach (var input in inputs)
			{
				if (input == index)
				{
					il.Emit(OpCodes.Ldloc, start);
					continue;
				}
				il.Emit(OpCodes.Ldarg_0);
				if (input is FieldDefinition field)
				{
					il.Emit(OpCodes.Ldflda, data);
					il.Emit(OpCodes.Ldfld, module.ImportReference(field));
					il.Emit(OpCodes.Ldloc, start);
					il.Emit(OpCodes.Conv_I);
					il.Emit(OpCodes.Sizeof, module.ImportReference(((PointerType)field.FieldType).ElementType));
					il.Emit(OpCodes.Mul);
					il.Emit(OpCodes.Add);
				}
				else
				{
					var local = input as VariableDefinition;
					var capture = addField("Arg" + job.Fields.Count, local?.VariableType ?? ((ParameterDefinition)input).ParameterType);
					emit(local != null ? Instruction.Create(OpCodes.Ldloc, local) : Instruction.Create(OpCodes.Ldarg, (ParameterDefinition)input));
					var arg = new ParameterDefinition(capture.FieldType);
					run.Parameters.Add(arg);
					dispatch.Emit(OpCodes.Ldloca, instance);
					dispatch.Emit(OpCodes.Ldarg, arg);
					dispatch.Emit(OpCodes.Stfld, capture);
					il.Emit(OpCodes.Ldfld, capture);
				}
			}
			il.Emit(OpCodes.Call, kernel);
			il.Emit(OpCodes.Ret);
			var scheduleJob = new GenericInstanceMethod(module.ImportReference(schedule));
			scheduleJob.GenericArguments.Add(job);
			dispatch.Emit(OpCodes.Ldarg_0);
			dispatch.Emit(OpCodes.Ldloc, instance);
			dispatch.Emit(OpCodes.Ldloc, chunk);
			dispatch.Emit(OpCodes.Callvirt, scheduleJob);
			dispatch.Emit(OpCodes.Pop);
			dispatch.Emit(OpCodes.Ldarg_0);
			dispatch.Emit(OpCodes.Callvirt, module.ImportReference(complete));
			dispatch.Emit(OpCodes.Ldc_I4_1);
			dispatch.Emit(OpCodes.Ret);
			emit(Instruction.Create(OpCodes.Call, run));
			emit(Instruction.Create(OpCodes.Brtrue, done));
		}
	}
}
