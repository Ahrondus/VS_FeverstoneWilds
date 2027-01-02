using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace FeverstoneWilds.Flight;

public sealed class GriffonRiderPoseSystem : ModSystem
{
    private const string PatchId = "feverstonewilds.griffonriderpose";
    private Harmony patches;

    public override void StartClientSide(ICoreClientAPI api)
    {
        patches = new Harmony(PatchId);
        patches.Patch(AccessTools.DeclaredMethod(typeof(PlayerHeadController), nameof(PlayerHeadController.OnFrame)),
            postfix: new HarmonyMethod(typeof(GriffonRiderPoseSystem), nameof(AlignPilot)));
    }

    private static void AlignPilot(EntityPlayer ___entityPlayer, ElementPose ___headPose, ElementPose ___neckPose)
    {
        if (___entityPlayer.MountedOn is not FlightRideableSeat seat || !seat.IsGriffonPilotSeat) return;

        float facing = seat.Entity.Pos.Yaw + (seat.Config.MountRotation?.Y ?? 0f) * GameMath.DEG2RAD;
        ___entityPlayer.BodyYawLimits ??= new AngleConstraint(facing, 0f);
        ___entityPlayer.BodyYawLimits.X = facing;
        ___entityPlayer.BodyYawLimits.Y = 0f;
        ___entityPlayer.BodyYaw = facing;

        // Clear only the procedural look offsets. Mouse aim and authored riding poses stay independent.
        ___headPose.degOffY = ___headPose.degOffZ = 0f;
        ___neckPose.degOffY = ___neckPose.degOffZ = 0f;
    }

    public override void Dispose()
    {
        patches?.UnpatchAll(PatchId);
        base.Dispose();
    }
}
