using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod;
using MonoMod.Cil;
using Quintessential;
using System;
using System.IO;
using System.Linq;

internal class patch_PuzzleTipScreen {
    [MonoModILInject(".ctor")]
    static void PatchTipSolution(MethodDefinition method, CustomAttribute attribute) {
        ILCursor cursor = new(new ILContext(method));
        MethodDefinition getTipSolution = method.DeclaringType.Methods.First(m => m.Name.Equals("GetSolutionForTip"));

        cursor.GotoNext(MoveType.Before, instr => instr.MatchLdstr("Content"));
        cursor.RemoveRange(3);
        cursor.Index += 2;
        Instruction start = cursor.Next;

        cursor.GotoNext(MoveType.After, instr => instr.MatchCall("Solution", "GetSolutionAt"));
        int endIndex = cursor.Index;
        cursor.Goto(start);
        cursor.RemoveRange(endIndex - cursor.Index);
        cursor.EmitCall(getTipSolution);
    }

    private static Maybe<Solution> GetSolutionForTip(string fileName) {
        if (!fileName.Contains('.')) fileName += ".solution";

        for (int i = QuintessentialLoader.ModContentDirectories.Count - 1; i >= 0; i--) {
            string contentDir = QuintessentialLoader.ModContentDirectories[i];
            try {
                string path = Path.Combine(contentDir, "Content", "tips", fileName);
                if (!File.Exists(path)) continue;

                return Solution.GetSolutionAt(path);
            } catch { }
        }
        if (!File.Exists(Path.Combine("Content", "tips", fileName))) throw new Exception("Failed to find tip solution file at: " + Path.Combine("Content", "tips", fileName));

        return Solution.GetSolutionAt(Path.Combine("Content", "tips", fileName));
    }
}
