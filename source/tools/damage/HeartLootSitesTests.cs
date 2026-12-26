// SPDX-License-Identifier: GPL-3.0-or-later
// The two vanilla loot methods MeleeHeartDropSystem edits, read from tModLoader.dll (the installed one, or the paths given as arguments), and
// synthetic bodies a future update could bring.
using System.Reflection;
using MeleeTerraria.Common.Combat;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class HeartLootSitesTests
{
	static int _checks, _failed;

	static void Check(bool ok, string what)
	{
		_checks++;
		if (ok) return;
		_failed++;
		Console.WriteLine("FAIL " + what);
	}

	static void Real(string dll)
	{
		using var module = ModuleDefinition.ReadModule(dll);
		TypeDefinition npc = module.GetType("Terraria.NPC");
		foreach (var (name, want) in new[] { ("NPCLoot_DropCommonLifeAndMana", HeartLootSites.CommonHearts), ("NPCLoot_DropHeals", HeartLootSites.SpecialHearts) })
		{
			MethodDefinition m = npc.Methods.SingleOrDefault(x => x.Name == name);
			Check(m != null, name + " exists");
			if (m == null) continue;
			bool ok = HeartLootSites.Supported(m.Body.Instructions, want, out int sites, out int constants);
			Check(ok && sites == want, $"{name}: {sites} calls for {constants} hearts, wanted {want} ({dll})");
			foreach (Instruction i in m.Body.Instructions)
				if (i.Operand is MethodReference r && r.Name == "NewItem")
					Check(HeartLootSites.IsHeartCall(i) == (Type(i) == 58), $"{name}: the item {Type(i)} at IL_{i.Offset:x4} is told apart");
		}
		// a heart NPC started to make anywhere else would drop next to the mod's. A boss's own potions and hearts stay as vanilla drops them.
		foreach (MethodDefinition m in npc.Methods.Concat(npc.NestedTypes.SelectMany(t => t.Methods)))
			if (m.HasBody && m.Name is not ("NPCLoot_DropCommonLifeAndMana" or "NPCLoot_DropHeals" or "DoDeathEvents_DropBossPotionsAndHearts"))
				Check(!m.Body.Instructions.Any(HeartLootSites.IsHeartCall), m.Name + " makes no heart of its own");
	}

	static int Type(Instruction call)
	{
		Instruction i = call;
		for (int n = 0; n < 6 && i != null; n++) i = i.Previous;
		return i?.Operand is sbyte or int ? Convert.ToInt32(i.Operand) : -1;
	}

	/// <summary>A body that makes one item with NewItem; <paramref name="longOverload"/> adds a parameter to the method called.</summary>
	static List<Instruction> Body(ModuleDefinition module, int type, bool wide = false, bool longOverload = false, bool typeFromLocal = false, bool used = false, bool jump = false)
	{
		var item = new TypeReference("Terraria", "Item", module, module);
		var source = new TypeReference("Terraria.DataStructures", "IEntitySource", module, module);
		var newItem = new MethodReference("NewItem", module.TypeSystem.Int32, item);
		TypeReference n = module.TypeSystem.Int32, b = module.TypeSystem.Boolean;
		foreach (TypeReference p in new[] { source, n, n, n, n, n, n, b, n, b, b }) newItem.Parameters.Add(new ParameterDefinition(p));
		if (longOverload) newItem.Parameters.Insert(1, new ParameterDefinition(n));
		var il = new Mono.Cecil.Cil.MethodBody(new MethodDefinition("M", Mono.Cecil.MethodAttributes.Static, module.TypeSystem.Void)).GetILProcessor();
		il.Emit(OpCodes.Ldnull);
		for (int i = 0; i < 4 + (longOverload ? 1 : 0); i++) il.Emit(OpCodes.Ldc_I4_0);
		if (wide) il.Emit(OpCodes.Ldc_I4, type); else il.Emit(OpCodes.Ldc_I4_S, (sbyte)type);
		if (typeFromLocal) { il.Emit(OpCodes.Stloc_0); il.Emit(OpCodes.Ldloc_0); }
		il.Emit(OpCodes.Ldc_I4_1);
		for (int i = 0; i < 4; i++) il.Emit(OpCodes.Ldc_I4_0);
		Instruction call = il.Create(OpCodes.Call, newItem);
		if (jump) { il.Emit(OpCodes.Br_S, call); il.Emit(OpCodes.Ldc_I4_1); }   // "x ? 0 : 1" as the last argument: a jump lands on the call
		il.Append(call);
		il.Emit(used ? OpCodes.Stloc_0 : OpCodes.Pop);
		return il.Body.Instructions.ToList();
	}

	static void Synthetic()
	{
		using var module = ModuleDefinition.CreateModule("synthetic", ModuleKind.Dll);
		bool Ok(List<Instruction> body, int known = 1) => HeartLootSites.Supported(body, known, out _, out _);
		Check(Ok(Body(module, 58)), "a heart is replaced");
		Check(Ok(Body(module, 58, wide: true)), "a heart written as a wide constant is replaced");
		Check(!Ok(Body(module, 23)), "a method that makes no heart is refused");
		Check(!Ok(Body(module, 184, wide: true)), "mana alone is refused");
		Check(!Ok(Body(module, 58, longOverload: true)), "another overload of NewItem is refused");
		Check(!Ok(Body(module, 58).Concat(Body(module, 58, typeFromLocal: true)).ToList()), "a heart made in a way this file does not know refuses the whole method");
		Check(!Ok(new List<Instruction>()), "an empty body is refused");
		Check(!Ok(Body(module, 58), 2), "hearts moved out of the method refuse it");
		Check(Ok(Body(module, 58).Concat(Body(module, 58)).ToList()), "one more heart written the same way is replaced too");
		Check(!Ok(Body(module, 58, used: true)), "a heart whose index is used is refused");
		Check(!Ok(Body(module, 58, jump: true)), "a jump that lands on the call is refused");
	}

	static int Main(string[] args)
	{
		string tml = typeof(HeartLootSitesTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "TML").Value;
		foreach (string dll in args.Length > 0 ? args : new[] { Path.Combine(tml, "tModLoader.dll") }) Real(dll);
		Synthetic();
		Console.WriteLine(_failed == 0 ? $"TEST PASS heartsites {_checks} checks" : $"TEST FAIL heartsites {_failed}/{_checks}");
		return _failed == 0 ? 0 : 1;
	}
}
