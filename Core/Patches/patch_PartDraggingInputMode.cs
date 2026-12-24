using Mono.Cecil;
using MonoMod;
using MonoMod.Cil;
using System.Collections.Generic;
using System.Linq;

internal class patch_PartDraggingInputMode {

    [MonoModILInject("StartInputMode")]
    static void PatchCloneLimitedPart(MethodDefinition method, CustomAttribute attribute) {
        ILCursor cursor = new(new ILContext(method));
        MethodDefinition checkLimited = method.DeclaringType.Methods.First(m => m.Name.Equals("IsPartLimited"));

        cursor.GotoNext(MoveType.After, instr => instr.MatchLdfld("Puzzle", "limitedPartAmounts"));
        cursor.Remove();
        cursor.EmitLdloc2();
        cursor.EmitCall(checkLimited);
    }

    static bool IsPartLimited(Dictionary<PartType, int> limits, Part part) {
        return limits.Any( l => l.Key == part.GetType());
    }
}
