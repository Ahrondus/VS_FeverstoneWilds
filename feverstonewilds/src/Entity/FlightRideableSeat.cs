using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace FeverstoneWilds.Flight;

public class FlightRideableSeat : EntityRideableSeat
{
    private readonly Matrixf bankTransform = new Matrixf();
    private readonly AnimationMetaData carryAnimation = new AnimationMetaData
    {
        Code = "fsw-griffon-carried", Animation = "lie", Weight = 10,
        BlendMode = EnumAnimationBlendMode.Add, SuppressDefaultAnimation = true
    }.Init();

    public override EnumMountAngleMode AngleMode =>
        Config.Controllable && Entity.GetBehavior<Behavior.BehaviorFlight>()?.IsFlying == true
            ? EnumMountAngleMode.Unaffected : base.AngleMode;

    public override AnimationMetaData SuggestedAnimation => !Config.Controllable && Config.APName == "FaceAP"
        ? carryAnimation : base.SuggestedAnimation;

    public FlightRideableSeat(IMountable mountable, string seatId, SeatConfig config)
        : base(mountable, seatId, config) { }

    public override bool CanMount(EntityAgent rider)
    {
        // FaceAP is involuntary ability pickup, not public riding access.
        if (Config.APName != "FaceAP" && !Commands.FSWildsBehavior.CanRideCompanion(Entity, rider)) return false;
        return base.CanMount(rider);
    }

    private float? airborneCameraYaw;

    public override EntityPos SeatPosition
    {
        get
        {
            var position = base.SeatPosition;
            // Pre.5 applies the seat yaw delta to first-person mouse yaw even in
            // Unaffected angle mode. Keep the seat translation, but give the pilot
            // a fixed yaw reference for this flight.
            if (Entity.Api is ICoreClientAPI client && Passenger == client.World.Player?.Entity
                && Passenger != null && AngleMode == EnumMountAngleMode.Unaffected && Config.Controllable)
            {
                airborneCameraYaw ??= position.Yaw;
                position.Yaw = airborneCameraYaw.Value;
            }
            else
            {
                airborneCameraYaw = null;
            }
            return position;
        }
    }

    public override Matrixf RenderTransform
    {
        get
        {
            Matrixf baseTransform = base.RenderTransform;
            bool legacySeat = Config.MountOffset != null;
            if (Entity.World.Side != EnumAppSide.Client || Passenger == null || legacySeat)
            {
                return baseTransform;
            }

            IAnimator animator = Entity.AnimManager?.Animator;
            if (animator == null || (!IsBankRunning(animator, "flightbankleft") && !IsBankRunning(animator, "flightbankright")))
            {
                return baseTransform;
            }

            AttachmentPointAndPose attachment = animator.GetAttachmentPointPose(Config.APName);
            if (attachment == null) return baseTransform;

            float[] pose = attachment.AnimModelMatrix;
            float roll = (float)Math.Atan2(pose[6], pose[5]);
            float yaw = Entity.Pos.Yaw + GameMath.PIHALF;
            
            Vec3f riderOffset = Config.RiderOffset;
            float offsetX = riderOffset?.X ?? 0;
            float offsetY = riderOffset?.Y ?? 0;
            float offsetZ = riderOffset?.Z ?? 0;

            return bankTransform.Identity()
                .RotateY(yaw)
                .Translate(-offsetX, -offsetY, -offsetZ)
                .RotateX(roll)
                .Translate(offsetX, offsetY, offsetZ)
                .RotateY(-yaw)
                .Mul(baseTransform);
        }
    }

    private static bool IsBankRunning(IAnimator animator, string animation)
    {
        return animator.GetAnimationState(animation)?.Running == true;
    }
}
