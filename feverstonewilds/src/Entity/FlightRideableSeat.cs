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
    private readonly Matrixf saddleRotation = new Matrixf();
    private ShapeElement saddleElement;
    private float[] inverseSaddleRestPose;
    internal bool IsGriffonPilotSeat => Config.Controllable && Config.APName == "Rider"
        && Entity.Code.Domain == "feverstonewilds" && Entity.Code.Path.StartsWith("griffon-", StringComparison.Ordinal);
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
            if (animator == null) return baseTransform;
            AttachmentPointAndPose attachment = animator.GetAttachmentPointPose(Config.APName);
            if (attachment == null) return baseTransform;

            if (IsGriffonPilotSeat)
            {
                ShapeElement saddle = attachment.AttachPoint.ParentElement;
                if (saddle == null) return baseTransform;
                if (saddle != saddleElement)
                {
                    // The joint cache can predate parent resolution. Capture the rest
                    // transform from the resolved hierarchy used by this animator.
                    inverseSaddleRestPose = saddle.GetInverseModelMatrix();
                    saddleElement = saddle;
                }
                return ApplySaddlePose(baseTransform, attachment.AnimModelMatrix, inverseSaddleRestPose,
                    Entity.Pos.Yaw + GameMath.PIHALF, Config.RiderOffset);
            }

            bool mountedBank = IsBankRunning(animator, "mounted-bank-left") || IsBankRunning(animator, "mounted-bank-right");
            if (!mountedBank && !IsBankRunning(animator, "flightbankleft") && !IsBankRunning(animator, "flightbankright"))
            {
                return baseTransform;
            }

            float[] pose = attachment.AnimModelMatrix;
            float roll = mountedBank ? animator.GetPosebyName("body").degX * GameMath.DEG2RAD : (float)Math.Atan2(pose[6], pose[5]);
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

    private Matrixf ApplySaddlePose(Matrixf baseTransform, float[] pose, float[] inverseRestPose, float yaw, Vec3f offset)
    {
        // SeatPosition already follows the animated attachment. Apply only its change
        // in orientation, pivoting around the saddle rather than the rider's feet.
        saddleRotation.Set(pose).Mul(inverseRestPose);
        saddleRotation.Values[12] = saddleRotation.Values[13] = saddleRotation.Values[14] = 0;
        float x = offset?.X ?? 0, y = offset?.Y ?? 0, z = offset?.Z ?? 0;
        return bankTransform.Identity().RotateY(yaw).Translate(-x, -y, -z)
            .Mul(saddleRotation).Translate(x, y, z).RotateY(-yaw).Mul(baseTransform);
    }

    private static bool IsBankRunning(IAnimator animator, string animation)
    {
        return animator.GetAnimationState(animation)?.Running == true;
    }
}
