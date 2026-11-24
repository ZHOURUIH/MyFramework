using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace EasyECS.CodeGen
{
	// Only extract a full, forward, per-row numeric loop. The original IL is the small-list path.
	internal sealed class ECSBurstLoop
	{
		private const int MIN_BURST_COUNT = 32;
		private const int MIN_CLAMP_BURST_COUNT = 12;
		private readonly MethodDefinition mCaller;
		private readonly MethodDefinition mKernel;
		private readonly MethodDefinition mViewGetter;
		private readonly VariableDefinition mIndex;
		private readonly VariableDefinition mKernelIndex;
		private readonly Instruction[] mReceiver;
		private readonly Instruction mIncrement;
		private readonly TypeDefinition mView;
		private readonly TypeReference mRowType;
		private readonly ILProcessor mIL;
		private readonly Dictionary<object, ParameterDefinition> mInputs = new Dictionary<object, ParameterDefinition>();
		private readonly List<object> mInputOrder = new List<object>();
		private readonly HashSet<VariableDefinition> mWritten = new HashSet<VariableDefinition>();
		private readonly Dictionary<VariableDefinition, VariableDefinition> mLocals = new Dictionary<VariableDefinition, VariableDefinition>();
		private readonly HashSet<VariableDefinition> mDefined = new HashSet<VariableDefinition>();
		private readonly Dictionary<Instruction, HashSet<VariableDefinition>> mJoins = new Dictionary<Instruction, HashSet<VariableDefinition>>();
		private readonly Dictionary<Instruction, Instruction> mLabels = new Dictionary<Instruction, Instruction>();
		private readonly List<Instruction> mBranches = new List<Instruction>();
		private readonly List<(Instruction FirstBound, Instruction Call, OpCode Invalid)> mClampBounds =
			new List<(Instruction, Instruction, OpCode)>();
		private ModuleDefinition module => mCaller.Module;

		internal static void tryRewrite(MethodDefinition caller, Instruction end, TypeDefinition kernels,
			System.Func<MethodDefinition, MethodReference> bind, MethodReference enabled, TypeDefinition parallel)
		{
			if (!(end.Operand is Instruction first) || first.Offset >= end.Offset || end.Next == null) return;
			Instruction countLoad = end.Previous;
			var cachedCount = countLoad?.OpCode == OpCodes.Ldloc ? (VariableDefinition)countLoad.Operand : null;
			Instruction getter = countLoad;
			if (cachedCount != null)
			{
				// A cached count must come from the same list expression used by the row accesses.
				Instruction assignment = countLoad.Previous;
				while (assignment != null && !isLocal(assignment, OpCodes.Stloc, cachedCount)) assignment = assignment.Previous;
				getter = assignment?.Previous;
			}
			if (getter?.OpCode != OpCodes.Callvirt || !(getter.Operand is MethodReference count) ||
				count.Name != "get_Count" || count.HasParameters || count.ReturnType.MetadataType != MetadataType.Int32 ||
				!count.DeclaringType.Name.EndsWith("_ECSList", System.StringComparison.Ordinal)) return;
			Instruction receiverEnd = getter.Previous;
			Instruction receiver = receiverEnd?.OpCode == OpCodes.Ldfld ? receiverEnd.Previous : receiverEnd;
			if (receiver == null || (receiver.OpCode != OpCodes.Ldarg && receiver.OpCode != OpCodes.Ldloc &&
				receiver.OpCode != OpCodes.Ldsfld)) return;
			Instruction condition = cachedCount == null ? receiver.Previous : countLoad.Previous;
			if (condition?.OpCode != OpCodes.Ldloc || !(condition.Operand is VariableDefinition index) ||
				index.VariableType.MetadataType != MetadataType.Int32) return;
			Instruction gate = first.Previous;
			Instruction increment = condition.Previous?.Previous?.Previous?.Previous;
			if (gate?.OpCode != OpCodes.Br || gate.Operand != condition || !isLocal(gate.Previous, OpCodes.Stloc, index) ||
				!isInt(gate.Previous.Previous, 0) || !isLocal(increment, OpCodes.Ldloc, index) || !isInt(increment.Next, 1) ||
				increment.Next.Next.OpCode != OpCodes.Add || !isLocal(condition.Previous, OpCodes.Stloc, index) ||
				first.Offset >= increment.Offset) return;
			// A direct local/argument count captured immediately before the loop is already current.
			bool recheckCount = cachedCount != null && (getter.Next.Next != gate.Previous.Previous ||
				receiver != receiverEnd || receiver.OpCode == OpCodes.Ldsfld);
			bool bypassesCount(Instruction target) => target.Offset >= getter.Offset && target.Offset <= gate.Previous.Previous.Offset;
			// Both the index and the cached length must be initialized on every entry to the loop.
			bool entersLoop(Instruction target) => target.Offset >= gate.Previous.Offset && target.Offset <= end.Offset;
			foreach (var i in caller.Body.Instructions)
			{
				if (cachedCount != null && !recheckCount && ((i.Operand is Instruction branch && bypassesCount(branch)) ||
					(i.Operand is Instruction[] labels && labels.Any(bypassesCount)))) recheckCount = true;
				if (i.Offset >= gate.Offset && i.Offset <= end.Offset) continue;
				if ((i.Operand is Instruction target && entersLoop(target)) || (i.Operand is Instruction[] targets && targets.Any(entersLoop))) return;
			}
			foreach (var handler in caller.Body.ExceptionHandlers)
			{
				foreach (var boundary in new[] { handler.TryStart, handler.TryEnd, handler.HandlerStart, handler.HandlerEnd, handler.FilterStart })
				{
					if (boundary != null && boundary.Offset >= gate.Offset && boundary.Offset <= end.Next.Offset) return;
				}
			}
			var list = count.DeclaringType.Resolve();
			if (list == null || !list.IsSealed || !list.CustomAttributes.Any(a => a.AttributeType.FullName == "EasyECS.ECSGeneratedForAttribute" &&
				assemblyName(a.AttributeType) == "EasyECS.Runtime") || !list.Fields.Any(f => f.Name == "IsUnsafeBackend" &&
				f.IsLiteral && Equals(f.Constant, true))) return;
			var view = list.Methods.FirstOrDefault(m => m.Name == "GetBurstView" && !m.HasParameters);
			var getRef = list.Methods.FirstOrDefault(m => m.Name == "GetRef" && m.Parameters.Count == 1);
			if (getRef == null || view?.ReturnType.DeclaringType == null || !sameType(view.ReturnType.DeclaringType, list)) return;
			var loop = new ECSBurstLoop(caller, view, getRef.ReturnType, index, increment,
				receiver == receiverEnd ? new[] { receiver } : new[] { receiver, receiverEnd }, kernels.Methods.Count);
			if (!loop.build(first, end.Next, cachedCount)) return;
			kernels.Methods.Add(loop.mKernel);
			loop.insertCall(gate, end, count, cachedCount, recheckCount, bind == null ? loop.mKernel : bind(loop.mKernel), enabled, parallel);
		}

		private ECSBurstLoop(MethodDefinition caller, MethodDefinition view, TypeReference rowType, VariableDefinition index,
			Instruction increment, Instruction[] receiver, int number)
		{
			mCaller = caller;
			mViewGetter = view;
			mView = view.ReturnType.Resolve();
			mRowType = rowType;
			mIndex = index;
			mIncrement = increment;
			mReceiver = receiver;
			mKernel = new MethodDefinition("Loop" + number, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, module.TypeSystem.Void);
			mKernel.Parameters.Add(new ParameterDefinition("count", ParameterAttributes.None, module.TypeSystem.Int32));
			mKernelIndex = new VariableDefinition(module.TypeSystem.Int32);
			mKernel.Body.Variables.Add(mKernelIndex);
			mKernel.Body.InitLocals = true;
			mIL = mKernel.Body.GetILProcessor();
		}

		private bool build(Instruction first, Instruction exit, VariableDefinition cachedCount)
		{
			for (var i = first; i != mIncrement; i = i.Next)
			{
				if (i.OpCode == OpCodes.Stloc) mWritten.Add((VariableDefinition)i.Operand);
			}
			// A reduction, escaping row reference or live-out temporary must keep the original loop.
			if (mWritten.Contains(mIndex) || (cachedCount != null && mWritten.Contains(cachedCount))) return false;
			var outside = mCaller.Body.Instructions.Where(i => (i.Offset < first.Offset || i.Offset >= mIncrement.Offset) &&
				(i.OpCode == OpCodes.Ldloc || i.OpCode == OpCodes.Ldloca) && mWritten.Contains((VariableDefinition)i.Operand)).ToArray();
			foreach (var read in outside)
			{
				// Address-taken numeric locals may also be observed through an alias.
				if (read.OpCode == OpCodes.Ldloca && !(read.Next?.Operand is MethodReference getter &&
					read.Next.OpCode == OpCodes.Call && sameType(getter.DeclaringType, mRowType) &&
					getter.Name.StartsWith("get_", System.StringComparison.Ordinal))) return false;
				if (mCaller.Body.ExceptionHandlers.Any(h => read.Offset >= (h.FilterStart ?? h.HandlerStart).Offset &&
					(h.HandlerEnd == null || read.Offset < h.HandlerEnd.Offset))) return false;
			}
			foreach (var local in outside.Select(i => (VariableDefinition)i.Operand).Distinct())
			{
				if (isLiveAtExit(exit, local)) return false;
			}
			var condition = Instruction.Create(OpCodes.Ldloc, mKernelIndex);
			mIL.Emit(OpCodes.Ldc_I4_0);
			mIL.Emit(OpCodes.Stloc, mKernelIndex);
			mIL.Emit(OpCodes.Br, condition);
			for (var i = first; i != mIncrement;)
			{
				if (mJoins.TryGetValue(i, out var incoming)) mDefined.IntersectWith(incoming);
				var start = i;
				var before = mKernel.Body.Instructions[mKernel.Body.Instructions.Count - 1];
				if (!emitOperation(ref i)) return false;
				mLabels.Add(start, before.Next);
			}
			if (!mInputOrder.Any(v => v is FieldDefinition)) return false;
			var advance = Instruction.Create(OpCodes.Ldloc, mKernelIndex);
			mLabels.Add(mIncrement, advance);
			foreach (var branch in mBranches)
			{
				if (!mLabels.TryGetValue((Instruction)branch.Operand, out var target)) return false;
				branch.Operand = target;
			}
			mIL.Append(advance);
			mIL.Emit(OpCodes.Ldc_I4_1);
			mIL.Emit(OpCodes.Add);
			mIL.Emit(OpCodes.Stloc, mKernelIndex);
			mIL.Append(condition);
			mIL.Emit(OpCodes.Ldarg, mKernel.Parameters[0]);
			mIL.Emit(OpCodes.Blt, mLabels[first]);
			mIL.Emit(OpCodes.Ret);
			return true;
		}

		// Roslyn can reuse a slot in a later loop. It only escapes if a path reads it before the next store.
		private static bool isLiveAtExit(Instruction exit, VariableDefinition local)
		{
			var pending = new Stack<Instruction>();
			var visited = new HashSet<Instruction>();
			pending.Push(exit);
			while (pending.Count > 0)
			{
				for (var i = pending.Pop(); i != null && visited.Add(i); i = i.Next)
				{
					if (isLocal(i, OpCodes.Stloc, local)) break;
					if (isLocal(i, OpCodes.Ldloc, local) || isLocal(i, OpCodes.Ldloca, local)) return true;
					if (i.Operand is Instruction target) pending.Push(target);
					if (i.Operand is Instruction[] targets) foreach (var branch in targets) pending.Push(branch);
					if (i.OpCode.FlowControl == FlowControl.Branch || i.OpCode.FlowControl == FlowControl.Return ||
						i.OpCode.FlowControl == FlowControl.Throw) break;
				}
			}
			return false;
		}

		private bool emitOperation(ref Instruction i)
		{
			var next = i;
			foreach (var load in mReceiver)
			{
				if (next?.OpCode != load.OpCode || next.Operand != load.Operand) { next = null; break; }
				next = next.Next;
			}
			if (isLocal(next, OpCodes.Ldloc, mIndex) && next.Next.OpCode == OpCodes.Callvirt &&
				next.Next.Operand is MethodReference item && sameType(item.DeclaringType, mViewGetter.DeclaringType) &&
				(item.Name == "get_Item" || item.Name == "GetRef") && item.Parameters.Count == 1)
			{
				next = next.Next.Next;
				if (item.ReturnType is ByReferenceType value)
				{
					var field = mView.Fields.FirstOrDefault(f => f.FieldType is PointerType);
					if (mView.Fields.Count != 2 || field == null || !emitAddress(field, value.ElementType)) return false;
				}
				else
				{
					if (!sameType(item.ReturnType, mRowType) || next?.OpCode != OpCodes.Stloc ||
						!sameType(((VariableDefinition)next.Operand).VariableType, mRowType)) return false;
					mDefined.Add((VariableDefinition)next.Operand);
					mIL.Emit(OpCodes.Nop);
					next = next.Next;
				}
				i = next;
				return true;
			}
			if (i.OpCode == OpCodes.Ldloca && mDefined.Contains((VariableDefinition)i.Operand) &&
				i.Next.OpCode == OpCodes.Call && i.Next.Operand is MethodReference getter && sameType(getter.DeclaringType, mRowType) &&
				getter.Name.StartsWith("get_", System.StringComparison.Ordinal) && getter.ReturnType is ByReferenceType result)
			{
				string name = getter.Name.Substring(4);
				var field = mView.Fields.FirstOrDefault(f => f.Name == name);
				if (field == null || !emitAddress(field, result.ElementType)) return false;
				i = i.Next.Next;
				return true;
			}
			if (i.OpCode == OpCodes.Ldloc || i.OpCode == OpCodes.Stloc)
			{
				var local = (VariableDefinition)i.Operand;
				if (!numeric(local.VariableType)) return false;
				if (local == mIndex)
				{
					mIL.Emit(OpCodes.Ldloc, mKernelIndex);
					mIL.Emit(OpCodes.Ldarg, input(mIndex, local.VariableType));
					mIL.Emit(OpCodes.Add);
				}
				else if (!mWritten.Contains(local)) mIL.Emit(OpCodes.Ldarg, input(local, local.VariableType));
				else
				{
					if (i.OpCode == OpCodes.Stloc) mDefined.Add(local);
					else if (!mDefined.Contains(local)) return false;
					if (!mLocals.TryGetValue(local, out var copy))
					{
						copy = new VariableDefinition(module.ImportReference(local.VariableType));
						mKernel.Body.Variables.Add(copy);
						mLocals.Add(local, copy);
					}
					mIL.Emit(i.OpCode, copy);
				}
			}
			else if (i.OpCode == OpCodes.Ldarg && i.Operand is ParameterDefinition argument && numeric(argument.ParameterType))
				mIL.Emit(OpCodes.Ldarg, input(argument, argument.ParameterType));
			else if (i.Operand is Instruction target && (i.OpCode.FlowControl == FlowControl.Cond_Branch || i.OpCode == OpCodes.Br))
			{
				if (target.Offset <= i.Offset || target.Offset > mIncrement.Offset) return false;
				if (mJoins.TryGetValue(target, out var previous)) previous.IntersectWith(mDefined);
				else mJoins.Add(target, new HashSet<VariableDefinition>(mDefined));
				var branch = Instruction.Create(i.OpCode, target);
				mIL.Append(branch);
				mBranches.Add(branch);
			}
			else if (i.OpCode == OpCodes.Call && i.Operand is MethodReference method)
			{
				if (!emitClamp(i, method)) return false;
			}
			else if (isArithmetic(i.OpCode.Code))
			{
				mIL.Append(copyInstruction(i));
				if (i.Next != null && isWideLiteral(i.Next))
				{
					i = i.Next;
					mIL.Append(copyInstruction(i));
				}
			}
			else return false;
			i = i.Next;
			return true;
		}

		private bool emitClamp(Instruction call, MethodReference method)
		{
			var type = method.ReturnType;
			if (method.Name != "Clamp" || method.HasThis || method.DeclaringType.FullName != "System.Math" ||
				assemblyName(method.DeclaringType) != module.TypeSystem.Object.Scope.Name || !numeric(type) ||
				method.Parameters.Count != 3 || method.Parameters.Any(p => p.ParameterType.MetadataType != type.MetadataType)) return false;
			var maxBound = clampBoundStart(call.Previous);
			var minBound = maxBound == null ? null : clampBoundStart(maxBound.Previous);
			if (minBound == null) return false;
			// The entry guard can only reuse bounds loaded unchanged on every path to this call.
			bool targetsBounds(Instruction target) => target.Offset >= minBound.Offset && target.Offset <= call.Offset;
			if (mCaller.Body.Instructions.Any(i => (i.Operand is Instruction branch && targetsBounds(branch)) ||
				(i.Operand is Instruction[] targets && targets.Any(targetsBounds)))) return false;

			bool unsigned = type.MetadataType == MetadataType.UInt32 || type.MetadataType == MetadataType.UInt64;
			bool floating = type.MetadataType == MetadataType.Single || type.MetadataType == MetadataType.Double;
			mClampBounds.Add((minBound, call, unsigned ? OpCodes.Bgt_Un : OpCodes.Bgt));
			var maximum = new VariableDefinition(module.ImportReference(type));
			var minimum = new VariableDefinition(maximum.VariableType);
			var value = new VariableDefinition(maximum.VariableType);
			mKernel.Body.Variables.Add(maximum);
			mKernel.Body.Variables.Add(minimum);
			mKernel.Body.Variables.Add(value);
			var checkUpper = Instruction.Create(OpCodes.Ldloc, value);
			var done = Instruction.Create(OpCodes.Ldloc, value);
			mIL.Emit(OpCodes.Stloc, maximum);
			mIL.Emit(OpCodes.Stloc, minimum);
			mIL.Emit(OpCodes.Stloc, value);
			// With ordered bounds, two simple selects produce the same result. Skip unordered float comparisons.
			mIL.Emit(OpCodes.Ldloc, value);
			mIL.Emit(OpCodes.Ldloc, minimum);
			mIL.Emit(unsigned || floating ? OpCodes.Bge_Un : OpCodes.Bge, checkUpper);
			mIL.Emit(OpCodes.Ldloc, minimum);
			mIL.Emit(OpCodes.Stloc, value);
			mIL.Append(checkUpper);
			mIL.Emit(OpCodes.Ldloc, maximum);
			mIL.Emit(unsigned || floating ? OpCodes.Ble_Un : OpCodes.Ble, done);
			mIL.Emit(OpCodes.Ldloc, maximum);
			mIL.Emit(OpCodes.Stloc, value);
			mIL.Append(done);
			return true;
		}

		private Instruction clampBoundStart(Instruction load)
		{
			if (load == null) return null;
			switch (load.OpCode.Code)
			{
				case Code.Ldc_I4: case Code.Ldc_I8: case Code.Ldc_R4: case Code.Ldc_R8:
					return load;
				case Code.Conv_I8: case Code.Conv_U8:
					return isWideLiteral(load) ? load.Previous : null;
				case Code.Ldarg:
					return load.Operand is ParameterDefinition p && numeric(p.ParameterType) ? load : null;
				case Code.Ldloc:
					var local = (VariableDefinition)load.Operand;
					return local != mIndex && !mWritten.Contains(local) && numeric(local.VariableType) ? load : null;
				default: return null;
			}
		}

		private static bool isWideLiteral(Instruction i) => (i.OpCode == OpCodes.Conv_I8 || i.OpCode == OpCodes.Conv_U8) &&
			i.Previous?.OpCode == OpCodes.Ldc_I4;

		private bool emitAddress(FieldDefinition field, TypeReference value)
		{
			if (!(field.FieldType is PointerType ptr) || !numeric(value) || !sameType(ptr.ElementType, value)) return false;
			mIL.Emit(OpCodes.Ldarg, input(field, field.FieldType));
			mIL.Emit(OpCodes.Ldloc, mKernelIndex);
			mIL.Emit(OpCodes.Conv_I);
			mIL.Emit(OpCodes.Ldc_I4, value.MetadataType == MetadataType.Int64 || value.MetadataType == MetadataType.UInt64 ||
				value.MetadataType == MetadataType.Double ? 8 : 4);
			mIL.Emit(OpCodes.Mul);
			mIL.Emit(OpCodes.Add);
			return true;
		}

		private ParameterDefinition input(object source, TypeReference type)
		{
			if (!mInputs.TryGetValue(source, out var parameter))
			{
				parameter = new ParameterDefinition(module.ImportReference(type));
				mKernel.Parameters.Add(parameter);
				mInputs.Add(source, parameter);
				mInputOrder.Add(source);
			}
			return parameter;
		}

		private void insertCall(Instruction gate, Instruction test, MethodReference count, VariableDefinition cachedCount, bool recheckCount,
			MethodReference entry, MethodReference enabled, TypeDefinition parallel)
		{
			var owner = new VariableDefinition(module.ImportReference(mViewGetter.DeclaringType));
			var view = new VariableDefinition(module.ImportReference(mView));
			var countLocal = cachedCount ?? new VariableDefinition(module.TypeSystem.Int32);
			mCaller.Body.Variables.Add(owner);
			mCaller.Body.Variables.Add(view);
			if (cachedCount == null) mCaller.Body.Variables.Add(countLocal);
			var il = mCaller.Body.GetILProcessor();
			void emit(Instruction instruction) => il.InsertBefore(gate, instruction);
			int minimumCount = mClampBounds.Count > 0 ? MIN_CLAMP_BURST_COUNT : MIN_BURST_COUNT;
			if (cachedCount != null)
			{
				emit(Instruction.Create(OpCodes.Ldloc, countLocal));
				emit(Instruction.Create(OpCodes.Ldc_I4, minimumCount));
				emit(Instruction.Create(OpCodes.Blt, gate));
			}
			foreach (var load in mReceiver) emit(copyInstruction(load));
			emit(Instruction.Create(OpCodes.Stloc, owner));
			if (cachedCount == null)
			{
				emit(Instruction.Create(OpCodes.Ldloc, owner));
				emit(Instruction.Create(OpCodes.Callvirt, count));
				emit(Instruction.Create(OpCodes.Stloc, countLocal));
				emit(Instruction.Create(OpCodes.Ldloc, countLocal));
				emit(Instruction.Create(OpCodes.Ldc_I4, minimumCount));
				emit(Instruction.Create(OpCodes.Blt, gate));
			}
			else if (recheckCount)
			{
				// A changed list must keep the original snapshot and its normal indexing behavior.
				emit(Instruction.Create(OpCodes.Ldloc, owner));
				emit(Instruction.Create(OpCodes.Brfalse, gate));
				emit(Instruction.Create(OpCodes.Ldloc, owner));
				emit(Instruction.Create(OpCodes.Callvirt, count));
				emit(Instruction.Create(OpCodes.Ldloc, countLocal));
				emit(Instruction.Create(OpCodes.Bne_Un, gate));
			}
			emit(Instruction.Create(OpCodes.Call, enabled));
			emit(Instruction.Create(OpCodes.Brfalse, gate));
			foreach (var clamp in mClampBounds)
			{
				for (var i = clamp.FirstBound; i != clamp.Call; i = i.Next) emit(copyInstruction(i));
				// Leave invalid bounds to Math.Clamp so the original loop keeps its exception and writes.
				emit(Instruction.Create(clamp.Invalid, gate));
			}
			emit(Instruction.Create(OpCodes.Ldloc, owner));
			emit(Instruction.Create(OpCodes.Callvirt, module.ImportReference(mViewGetter)));
			emit(Instruction.Create(OpCodes.Stloc, view));
			var single = Instruction.Create(OpCodes.Ldloc, countLocal);
			var keepOwner = Instruction.Create(OpCodes.Ldloc, owner);
			if (parallel != null)
			{
				ECSBurstParallel.emitDispatch(mKernel, parallel, owner, view, countLocal, mIndex, mInputOrder, emit, single, keepOwner);
			}
			emit(single);
			foreach (var source in mInputOrder)
			{
				if (source is FieldDefinition field)
				{
					emit(Instruction.Create(OpCodes.Ldloca, view));
					emit(Instruction.Create(OpCodes.Ldfld, module.ImportReference(field)));
				}
				else if (source == mIndex) emit(Instruction.Create(OpCodes.Ldc_I4_0));
				else if (source is VariableDefinition local) emit(Instruction.Create(OpCodes.Ldloc, local));
				else emit(Instruction.Create(OpCodes.Ldarg, (ParameterDefinition)source));
			}
			emit(Instruction.Create(OpCodes.Call, entry));
			// The list's finalizer owns the native allocation, so retain the owner through the synchronous call.
			var gc = new TypeReference("System", "GC", module, module.TypeSystem.Object.Scope);
			var keepAlive = new MethodReference("KeepAlive", module.TypeSystem.Void, gc);
			keepAlive.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
			emit(keepOwner);
			emit(Instruction.Create(OpCodes.Call, keepAlive));
			emit(Instruction.Create(OpCodes.Ldloc, countLocal));
			emit(Instruction.Create(OpCodes.Stloc, mIndex));
			emit(Instruction.Create(OpCodes.Br, test.Next));
			if (cachedCount != null) return;
			// The recognized body cannot change Count. Reuse it in the original scalar comparison, too.
			mReceiver[0].OpCode = OpCodes.Ldloc;
			mReceiver[0].Operand = countLocal;
			if (mReceiver.Length > 1)
			{
				mReceiver[1].OpCode = OpCodes.Nop;
				mReceiver[1].Operand = null;
			}
			test.Previous.OpCode = OpCodes.Nop;
			test.Previous.Operand = null;
		}

		private static bool isLocal(Instruction i, OpCode op, VariableDefinition local) => i?.OpCode == op && i.Operand == local;
		private static bool isInt(Instruction i, int value) => i?.OpCode == OpCodes.Ldc_I4 && (int)i.Operand == value;
		private static string assemblyName(TypeReference type) => type.Scope is ModuleDefinition owner ? owner.Assembly.Name.Name : type.Scope.Name;
		private static bool sameType(TypeReference a, TypeReference b) => a.FullName == b.FullName && assemblyName(a) == assemblyName(b);
		private static bool numeric(TypeReference type)
		{
			switch (type.MetadataType)
			{
				case MetadataType.Int32: case MetadataType.UInt32: case MetadataType.Single:
				case MetadataType.Int64: case MetadataType.UInt64: case MetadataType.Double: return true;
				default: return false;
			}
		}
		private static Instruction copyInstruction(Instruction source)
		{
			var copy = Instruction.Create(OpCodes.Nop);
			copy.OpCode = source.OpCode;
			copy.Operand = source.Operand;
			return copy;
		}
		private static bool isArithmetic(Code code)
		{
			switch (code)
			{
				case Code.Nop: case Code.Dup: case Code.Pop:
				case Code.Ldc_I4: case Code.Ldc_I8: case Code.Ldc_R4: case Code.Ldc_R8:
				case Code.Ldind_I4: case Code.Ldind_U4: case Code.Ldind_I8: case Code.Ldind_R4: case Code.Ldind_R8:
				case Code.Stind_I4: case Code.Stind_I8: case Code.Stind_R4: case Code.Stind_R8:
				case Code.Add: case Code.Sub: case Code.Mul: case Code.Neg: case Code.Not:
				case Code.And: case Code.Or: case Code.Xor: case Code.Shl: case Code.Shr: case Code.Shr_Un:
				case Code.Ceq: case Code.Cgt: case Code.Cgt_Un: case Code.Clt: case Code.Clt_Un:
					return true;
				default: return false;
			}
		}
	}
}
