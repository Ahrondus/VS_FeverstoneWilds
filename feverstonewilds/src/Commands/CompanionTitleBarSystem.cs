using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace FeverstoneWilds.Commands;

// Retain native dragging, menu and close handling, but use the surrounding panel background.
public class CompanionTitleBar : GuiElementDialogTitleBar
{
    public CompanionTitleBar(ICoreClientAPI api, GuiComposer composer, Action close,
        CairoFont font, ElementBounds bounds) : base(api, "", composer, close, font, bounds) { }
}

public class CompanionTitleBarSystem : ModSystem
{
    const string PatchId = "feverstonewilds.companiontitlebar";
    Harmony patches;

    public override void StartClientSide(ICoreClientAPI api) => patches = Install();

    public static Harmony Install()
    {
        var harmony = new Harmony(PatchId);
        harmony.Patch(AccessTools.Method(typeof(GuiElementDialogTitleBar), "ComposeTextElements"),
            transpiler: new HarmonyMethod(typeof(CompanionTitleBarSystem), nameof(UsePanelBackground)));
        return harmony;
    }

    public static bool UsesPanelBackground(GuiElementDialogTitleBar bar) => bar is CompanionTitleBar;

    static IEnumerable<CodeInstruction> UsePanelBackground(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        // Keep the bounds and scaled stroke-width setup for the native title and icons.
        int bounds = code.FindIndex(i => i.operand is MethodInfo m &&
            m.DeclaringType == typeof(ElementBounds) && m.Name == "CalcWorldBounds");
        int font = code.FindIndex(i => i.operand is MethodInfo m &&
            m.DeclaringType == typeof(CairoFont) && m.Name == "SetupContext");
        int textStart = font - 3; // ldarg.0, ldfld Font, ldarg.1, callvirt SetupContext
        int strokeWidthStore = code.FindIndex(bounds + 1, i => i.opcode == OpCodes.Stloc_0);
        int backgroundStart = strokeWidthStore + 1;
        if (bounds < 0 || strokeWidthStore < 0 || font < 0 || textStart <= backgroundStart ||
            code[textStart].opcode != OpCodes.Ldarg_0 || code[textStart + 1].opcode != OpCodes.Ldfld)
            return code; // Use the native title bar if the layout changes again.

        Label textLabel = generator.DefineLabel();
        code[textStart].labels.Add(textLabel);
        var check = new CodeInstruction(OpCodes.Ldarg_0);
        check.labels.AddRange(code[backgroundStart].labels);
        code[backgroundStart].labels.Clear();
        code.InsertRange(backgroundStart, new[] {
            check,
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CompanionTitleBarSystem), nameof(UsesPanelBackground))),
            new CodeInstruction(OpCodes.Brtrue, textLabel)
        });
        return code;
    }

    public override void Dispose()
    {
        patches?.UnpatchAll(PatchId);
        base.Dispose();
    }
}

public static class CompanionTitleBarComposer
{
    public static GuiComposer AddCompanionTitleBar(this GuiComposer composer, Action close,
        CairoFont font, ElementBounds bounds)
    {
        composer.AddInteractiveElement(new CompanionTitleBar(composer.Api, composer, close, font, bounds), "companionTitleBar");
        return composer;
    }
}
