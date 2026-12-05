using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod;
using MonoMod.Cil;
using MonoMod.InlineRT;
using Quintessential;
using Quintessential.Components;
using Quintessential.Serialization;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

public class patch_Solution : ISerializableComponentHolder<patch_Solution, ISolutionComponent> {

    #region ComponentSystem
    private Dictionary<Identifier, ISolutionComponent> Components;

    public void AddComponent(ISolutionComponent toAdd) {
        if (!RegisteredComponents.ContainsKey(toAdd.Id))
            RegisterComponent(toAdd.Id, null);
        if (Components.ContainsKey(toAdd.Id))
            throw new Exception("A component with the same " + toAdd.Id + " was already added to this Solution.");
        toAdd.OnBind(this);
        Components.Add(toAdd.Id, toAdd);
    }
    public void AddComponentSafe(Identifier id, Func<ISolutionComponent> ctor) {
        if (!RegisteredComponents.ContainsKey(id))
            RegisterComponent(id, null);
        if (Components.ContainsKey(id)) return;
        var component = ctor();
        if (id != component.Id) throw new Exception($"Id of created component '{component.Id}' not matching provided '{id}'.");
        component.OnBind(this);
        Components.Add(id, component);
    }
    public bool TryGetComponent(Identifier toGet, out ISolutionComponent extension) {
        return Components.TryGetValue(toGet, out extension);
    }
    public ISolutionComponent GetComponent(Identifier toGet) {
        if (!TryGetComponent(toGet, out var ext)) {
            throw new Exception("Identifier was not contained on object.");
        }
        return ext;
    }
    public ReadOnlyDictionary<Identifier, ISolutionComponent> GetComponents() {
        return new ReadOnlyDictionary<Identifier, ISolutionComponent>(Components);
    }
    public bool RemoveComponent(Identifier toRemove) {
        if (Components.TryGetValue(toRemove, out ISolutionComponent value))
            value.OnUnbind(this);
        return Components.Remove(toRemove);
    }
    public bool HasComponent(Identifier id) { return Components.ContainsKey(id); }

    internal static Dictionary<Identifier, Codec<ISolutionComponent>> RegisteredComponents = [];
    public static void RegisterComponent(Identifier Id, Codec<ISolutionComponent> codec) {
        RegisteredComponents[Id] = codec;
    }

    #endregion

    #region ComponentCalls

    internal void OnPlacementCheck(ref bool origReturnVal, Part part, HexIndex alternativeChamberPos, HexIndex offset, HexRotation rotationOffset, ref string? errorMessage) {
        Identifier[] componentIDs = [.. Components.Keys];
        for (int i = 0; i < componentIDs.Length; i++) {
            if (Components.TryGetValue(componentIDs[i], out var component))
                    component.OnPlacementCheck(ref origReturnVal, part, alternativeChamberPos, offset, rotationOffset, ref errorMessage);
        }
    }
    internal void OnCreateSnapshot(ref UndoSnapshot created) {
        Identifier[] componentIDs = [.. Components.Keys];
        for (int i = 0; i < componentIDs.Length; i++) {
            if (Components.TryGetValue(componentIDs[i], out var component))
                    component.OnCreateSnapshot(ref created);
        }
    }
    internal void OnRestoreSnapshot(UndoSnapshot restored) {
        Identifier[] componentIDs = [.. Components.Keys];
        for (int i = 0; i < componentIDs.Length; i++) {
            if (Components.TryGetValue(componentIDs[i], out var component))
                    component.OnRestoreSnapshot(restored);
        }
    }
    internal void OnMakeCopyOfSolution(ref Solution copy) {
        Identifier[] componentIDs = [.. Components.Keys];
        for (int i = 0; i < componentIDs.Length; i++) {
            if (Components.TryGetValue(componentIDs[i], out var component))
                    component.OnMakeCopyOfSolution(ref copy);
        }
    }

    [MonoModILInject("IsAllowedPlacement")]
    static void PatchRotateBy(MethodDefinition method, CustomAttribute attribute) {
        ILCursor cursor = new(new ILContext(method));
        MethodReference onCall = method.DeclaringType.Methods.First(f => f.Name.Equals("OnPlacementCheck"));
        method.Body.Variables.Add(new VariableDefinition(method.ReturnType));
        VariableDefinition cloned = method.Body.Variables[^1];
        while (cursor.TryGotoNext(instr => instr.MatchRet())) {
            cursor.EmitStloc(cloned);
            cursor.EmitLdarg0();
            cursor.EmitLdloca(cloned);
            cursor.EmitLdarg1();
            cursor.EmitLdarg2();
            cursor.EmitLdarg3();
            cursor.EmitLdarg(4);
            cursor.EmitLdarg(5);
            cursor.EmitCall(onCall);
            cursor.EmitLdloc(cloned);
            cursor.TryGotoNext(MoveType.After, instr => instr.MatchRet());
        }
    }
    [MonoModILInject("CreateSnapshot")]
    static void PatchSaveSnapshot(MethodDefinition method, CustomAttribute attribute) {
        ILCursor cursor = new(new ILContext(method));
        MethodReference onCall = method.DeclaringType.Methods.First(f => f.Name.Equals("OnCreateSnapshot"));
        cursor.GotoNext(instr => instr.MatchRet());
        method.Body.Variables.Add(new VariableDefinition(method.ReturnType));
        VariableDefinition cloned = method.Body.Variables[^1];
        cursor.EmitStloc(cloned);
        cursor.EmitLdarg0();
        cursor.EmitLdloca(cloned);
        cursor.EmitCall(onCall);
        cursor.EmitLdloc(cloned);
    }
    [MonoModILInject("RestoreSnapshot")]
    static void RestoreSnapshot(MethodDefinition method, CustomAttribute attribute) {
        ILCursor cursor = new(new ILContext(method));
        MethodReference onCall = method.DeclaringType.Methods.First(f => f.Name.Equals("OnRestoreSnapshot"));
        cursor.EmitLdarg0();
        cursor.EmitLdarg1();
        cursor.EmitCall(onCall);
    }
    [MonoModILInject("MakeCopyOfSolution")]
    static void PatchMakeCopy(MethodDefinition method, CustomAttribute attribute) {
        ILCursor cursor = new(new ILContext(method));
        MethodReference onCall = method.DeclaringType.Methods.First(f => f.Name.Equals("OnMakeCopyOfSolution"));
        cursor.GotoNext(instr => instr.MatchRet());
        cursor.Index--;
        cursor.EmitLdarg0();
        cursor.EmitLdloca(1);
        cursor.EmitCall(onCall);
    }

    #endregion

    #region Serialization

    [MonoModIgnore]
    private extern UndoSnapshot CreateSnapshot();
    [MonoModIgnore]
    private extern void OrderProgrammables();
    internal static readonly Codec<Dictionary<Identifier, ISolutionComponent>> componentsCodec = CatalogueCodec<Identifier, ISolutionComponent>.Create(
        RegisteredComponents, id => id.ToString(), str => new Identifier(str)
    );
    private static readonly Codec<Dictionary<ScoreMetric, int>> scoreCodec = DictCodec<ScoreMetric, int>.Create(
        Codecs.INT, (index) => index.ToString(), str => Enum.Parse<ScoreMetric>(str)
    );
    private static readonly Codec<List<Part>> partsCodec = ListCodec<Part>.Create(Codecs.PART);
    internal static readonly Codec<Solution> SOLUTION = Codec<Solution>.Create(
        Codecs.STRING.Seal("PuzzleId", (Solution solution) => solution.GetPuzzle().puzzleId),
        Codecs.STRING.Seal("NameOnDisc", (Solution solution) => solution.nameOnDisk.ToString()),
        Codecs.STRING.Seal("CreationTime", (Solution solution) => solution.creationTime.ToInvariant()),
        Codecs.STRING.Seal("Name", (Solution solution) => solution.name),
        scoreCodec.Seal("Scores", (Solution solution) => solution.scores),
        partsCodec.Seal("Parts", (Solution solution) => [.. solution.CollectPartsAndSubparts().Where(part => !part.GetIsFixed() && !part.GetType().isSubpart)]),
        componentsCodec.Seal("Components", (Solution solution) => ((patch_Solution)(object)solution).Components.Where(pair => RegisteredComponents[pair.Key] != null).ToDictionary()).WithDefault([]),
        (id, nameOnDisc, creationTime, name, scores, parts, components) => {
            if (!Puzzles.GetById(id).GetOrDefault(out Puzzle puzzle))
                throw new Exception($"Failed loading puzzle '{name}' puzzle with id '{id}' not found.");
            Solution solution = new(puzzle, name, SolutionNameOverride ?? SolutionNameOnDisk.Parse(nameOnDisc), DateTime.Parse(creationTime, CultureInfo.InvariantCulture)) {
                scores = scores,
                parts = [.. parts.Where(part => puzzle.HasPermissionForPart(part.GetType()))]
            };
            for (int i = 0; i < solution.parts.Count; i++) {
                solution.parts[0].SetupInputOutputFromSolution(solution, solution.parts[0].GetInputOutputIndex());
                solution.RepositionPart(solution.parts[0], solution.parts[0].GetHexPos()); // Replaces the part
            }
            foreach (var component in components) {
                if (((patch_Solution)(object)solution).HasComponent(component.Key))
                    ((patch_Solution)(object)solution).RemoveComponent(component.Key);
                ((patch_Solution)(object)solution).AddComponent(component.Value);
            }
            solution.undoRedoBuffer.ClearAndAdd(((patch_Solution)(object)solution).CreateSnapshot());
            ((patch_Solution)(object)solution).OrderProgrammables();
            return solution;
        }
    );

    private string ExtraFileExtension;

    [MonoModReplace]
    public void Save() {
        bool enabledVanillaFormat = true;

        var encoded = SOLUTION.Encode(JsonCodecMap.Instance, (Solution)(object)this);
        bool isVanillaSafe = false;
        if (enabledVanillaFormat) {
            try {
                Solution s = (Solution)(object)this;
                if (!s.parts.Any(part => ((patch_EditableProgram)(object)part.program).GetInstructions().Any(instr => ((patch_InstructionType)instr.Value).id == ':'))) {
                    var transformed = Solution.FromData(s.ToData(), s.nameOnDisk, s.creationTime);
                    if (transformed.HasValue())
                        isVanillaSafe = encoded.ToJsonString() == SOLUTION.Encode(JsonCodecMap.Instance, transformed.GetValue()).ToJsonString();
                }
            } catch { }
        }

        if (isVanillaSafe) {
            OrderProgrammables();
            ChangeFileExtension("", () => PlatformBridge.fileWriter.WriteFile(GetFilePath(), ((Solution)(object)this).ToData()));
        } else if (string.IsNullOrWhiteSpace(ExtraFileExtension)) {
            OrderProgrammables();
            ChangeFileExtension(".json", () => PlatformBridge.fileWriter.WriteAsciiStringToFile(GetFilePath(), encoded.ToJsonString()));
        } else if (ExtraFileExtension == ".json") {
            OrderProgrammables();
            PlatformBridge.fileWriter.WriteAsciiStringToFile(GetFilePath(), encoded.ToJsonString());
        } else if (ExtraFileExtension == ".jsonc") { // Human readable version of json
            OrderProgrammables();
            PlatformBridge.fileWriter.WriteAsciiStringToFile(GetFilePath(), encoded.ToString());
        } else
            throw new Exception("Invalid extra file extension '" + ExtraFileExtension + "' for solution from: " + GetFilePath());
    }

    private void ChangeFileExtension(string newExtension, Action save) {
        if (newExtension != ExtraFileExtension) {
            string toDelete = File.Exists(GetFilePath()) ? GetFilePath() : "";
            ExtraFileExtension = newExtension;
            if (save != null) {
                save();
                if (toDelete != "") {
                    // Can't do this because Save is async.
                    //var creationTime = File.GetCreationTime(toDelete);
                    File.Delete(toDelete);
                    //if (creationTime != default) File.SetCreationTime(GetFilePath(), creationTime);
                }
            }
        } else
            save?.Invoke();
    }

    [MonoModReplace]
    public string GetFilePath() {
        return Path.Combine(PlatformBridge.savePath, ((Solution)(object)this).nameOnDisk + Solution.fileExtension + ExtraFileExtension);
    }

    [MonoModIgnore] public static extern Maybe<Solution> orig_GetSolutionAt(string path);
    public static Maybe<Solution> GetSolutionAt(string path) {
        if (Path.GetExtension(path) == ".solution") {
            var orig = orig_GetSolutionAt(path);
            return orig;
        }
        if (Path.GetExtension(path) == ".json" || Path.GetExtension(path) == ".jsonc") {
            try {
                string file = File.ReadAllText(path);
                if (Path.GetExtension(path) == ".jsonc") file = DataSerializer.JsoncToJson(file);
                var orig = SOLUTION.Decode(JsonCodecMap.Instance, JsonNode.Parse(file));
                ((patch_Solution)(object)orig).ExtraFileExtension = Path.GetExtension(path);
                return orig;
            } catch { return MaybeHelper.empty; }
        }
        throw new Exception("Invalid extra file extension for solution file, failed to load. " + Path.GetExtension(path));
    }

    private static SolutionNameOnDisk? SolutionNameOverride = null;
    private Solution Clone(SolutionNameOnDisk nameForNewSolution) {
        var json = SOLUTION.Encode(JsonCodecMap.Instance, (Solution)(object)this);
        SolutionNameOverride = nameForNewSolution;
        var solution = SOLUTION.Decode(JsonCodecMap.Instance, json);
        SolutionNameOverride = null;

        if (InputManager.IsModifierKeyHeld(ModifierKeyType.Ctrl)) {
            PlatformBridge.fileWriter.WriteAsciiStringToFile(GetFilePath() + ".export.jsonc", json.ToString());
        }
        return solution;
    }
    [MonoModILInject("MakeCopyOfSolution")]
    static void PatchMakeCopyDataEdit(MethodDefinition method, CustomAttribute attribute) {
        ILCursor cursor = new(new ILContext(method));
        cursor.GotoNext(MoveType.Before, instr => instr.MatchCall("Solution", "FromData"));
        cursor.GotoNext(MoveType.Before, instr => instr.MatchStloc1());
        int index = cursor.Index;
        cursor.GotoPrev(MoveType.Before, instr => instr.MatchCallvirt("Solution", "ToData"));
        cursor.RemoveRange(index - cursor.Index);

        MethodDefinition clone = method.DeclaringType.Methods.First(m => m.Name == "Clone");
        cursor.EmitLdloc0();
        cursor.EmitCall(clone);
    }

    [MonoModILInject(".ctor")]
    static void PatchOutputPlaceDown(MethodDefinition method, CustomAttribute attribute) {
        ILCursor cursor = new(new ILContext(method));
        FieldDefinition shouldSkip = MonoModRule.Modder.FindType("PuzzleInputOutput").Resolve().Fields.First(f => f.Name.Equals("SkipReposition"));

        cursor.GotoNext(MoveType.After, instr => instr.MatchCall(out var m) && m.Name.Equals("HasValue"));
        cursor.Index++;
        cursor.Emit(OpCodes.Brtrue, cursor.Prev.Operand);
        cursor.Index--;
        cursor.EmitLdloc1();
        cursor.EmitLdfld(shouldSkip);

        cursor.GotoNext(MoveType.After, instr => instr.MatchCall(out var m) && m.Name.Equals("HasValue"));
        cursor.Index++;
        cursor.Emit(OpCodes.Brtrue, cursor.Prev.Operand);
        cursor.Index--;
        cursor.EmitLdloc(4);
        cursor.EmitLdfld(shouldSkip);
    }

    #endregion

    #region Ctor

    public void InitObjectsInCtor() {
        Components = [];
        ExtraFileExtension = "";
    }

    public void AddPuzzlePresets(patch_Puzzle p) {
        foreach (Part part in p.PresetParts) {
            Part clone = part.Clone((Solution)(object)this, MaybeHelper.empty);
            clone.SetRotation((Solution)(object)this, clone.GetRotation());
            ((Solution)(object)this).RepositionPart(clone, part.GetHexPos());
        }
        foreach (var component in p.PresetComponents) {
            if (RegisteredComponents[component.Key] != null) {
                var encoded = RegisteredComponents[component.Key].Encode(JsonCodecMap.Instance, component.Value);
                AddComponent(RegisteredComponents[component.Key].Decode(JsonCodecMap.Instance, encoded));
            }
        }
    }

    [MonoModILInject(".ctor")]
    static void PatchCtor(MethodDefinition method, CustomAttribute attribute) {

        if (!method.HasBody) {
            throw new Exception("Unable to patch Sim init. (no body)");
        }
        ILCursor cursor = new(new ILContext(method));
        MethodReference init = method.DeclaringType.Methods.First(f => f.Name.Equals("InitObjectsInCtor"));
        MethodReference addPresets = method.DeclaringType.Methods.First(f => f.Name.Equals("AddPuzzlePresets"));
        cursor.EmitLdarg0();
        cursor.EmitCall(init);

        cursor.GotoNext(MoveType.Before, instr => instr.MatchCallvirt("Solution", "OrderProgrammables"));
        cursor.EmitLdarg1();
        cursor.EmitCall(addPresets);
        cursor.EmitLdarg0();
    }

    [MonoModILInject(".ctor")]
    public static void PatchSolutionCtor(MethodDefinition method, CustomAttribute attrib) {
        method.IsAssembly = true;
    }

    #endregion
}
