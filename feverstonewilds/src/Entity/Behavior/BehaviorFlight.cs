using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace FeverstoneWilds.Flight.Behavior;

// Creative-style aerial movement for FlyingEntityAgent.
// Configurable via JSON
// Keeps Vintage Story's collision physics.
public class BehaviorFlight : EntityBehavior
{
    private enum EnumLandingSearchResult
    {
        Found,
        NoValidGround,
        Water
    }

    private const string MountedFlightTurnAttribute = "feverstonewilds:mountedFlightTurnDegrees";
    private const string MountedFlightPitchAttribute = "feverstonewilds:mountedFlightPitchDegrees";
    private const float MaximumFlightPitchDegrees = 90f;
    private float visualTurnDegrees;
    private float visualPitchDegrees;
    private float pilotPitchDegrees;
    private const string MountedPitchPose = "mounted-pitch";
    private const float LevelPitchFrame = 91f;

    public const string FlyingAttribute = "feverstonewilds:isFlying";
    public const string FlightAnimationSourceAttribute = "feverstonewilds:flightAnimationSource";
    public const string FlightAnimationAttribute = "feverstonewilds:flightAnimation";
    public const string FlightAnimationSpeedAttribute = "feverstonewilds:flightAnimationSpeed";
    public const string FlightAnimationWeightAttribute = "feverstonewilds:flightAnimationWeight";
    public const string FlightAnimationEaseInSpeedAttribute = "feverstonewilds:flightAnimationEaseInSpeed";
    public const string FlightAnimationEaseOutSpeedAttribute = "feverstonewilds:flightAnimationEaseOutSpeed";
    public const string FlightAnimationSuppressDefaultAttribute = "feverstonewilds:flightAnimationSuppressDefault";
    public const string PlayerFlightSpeedAttribute = "feverstonewilds:playerFlightSpeed";
    public const string PlayerFlightSprintSpeedAttribute = "feverstonewilds:playerFlightSprintSpeed";
    public const string PlayerFlightVerticalSpeedAttribute = "feverstonewilds:playerFlightVerticalSpeed";
    public const string PlayerFlightTakeoffSpeedAttribute = "feverstonewilds:playerFlightTakeoffSpeed";
    public const string PlayerFlightSteeringAttribute = "feverstonewilds:playerFlightSteering";
    public const string PlayerFlightTurnSpeedAttribute = "feverstonewilds:playerFlightTurnSpeed";
    private const double MaximumFlightHeightRatio = 0.95;
    private const long PlayerFlightFlapDurationMs = 15000;
    private const long PlayerFlightGlideDurationMs = 6000;

    private float flightSpeed;
    private float verticalSpeed;
    private float steering;
    private float arrivalDistance;
    private bool autoFlight;
    private float minGroundSeconds;
    private float maxGroundSeconds;
    private float minFlightSeconds;
    private float maxFlightSeconds;
    private float takeoffSpeed;
    private float landingSpeed;
    private float landingHeight;
    private float landingArrivalDistance;
    private string landingAnimation;
    private float landingAnimationSpeed;
    private float landingAnimationWeight;
    private float landingAnimationStartHeight;
    private int landingScanDepth;
    private float failedLandingDescent;
    private bool playerFlightEnabled;
    private float playerFlightSpeed;
    private float playerFlightSprintSpeed;
    private float playerFlightVerticalSpeed;
    private float playerFlightTakeoffSpeed;
    private float playerFlightSteering;
    private float playerFlightTurnSpeed;
    private float playerFlightLandingHeight;
    private string playerFlightAnimation;
    private string playerFlightSprintAnimation;
    private string playerFlightIdleAnimation;
    private string playerFlightAscendAnimation;
    private string playerFlightDescendAnimation;
    private long nextStateChangeMs;
    private long nestingGroundUntilMs;
    private Vec3d targetPosition;
    private bool hasTarget;
    private bool isLanding;
    private bool isAttacking;
    private bool isPlayerControlledFlight;
    private bool clientPlayerFlightActive;
    private bool playerFlightAscending;
    private bool playerFlightDescending;
    private bool playerFlightSprinting;
    private bool playerFlightLandingRequested;
    private long playerFlightInputUntilMs;
    private bool playerFlightGliding;
    private bool playerFlightCruiseSprinting;
    private long playerFlightPhaseUntilMs;
    private string mountedFlightAnimation;
    private bool landingAnimationStarted;
    private string clientAnimationSource;
    private string clientAnimation;
    private float clientAnimationSpeed;
    private float clientAnimationWeight;
    private float clientAnimationEaseInSpeed;
    private float clientAnimationEaseOutSpeed;
    private bool clientAnimationSuppressDefault;
    private string clientFlightTurnAnimation;
    private string clientFlightBankAnimation;

    public BehaviorFlight(Entity entity) : base(entity) { }

    public bool IsFlying => entity.WatchedAttributes.GetBool(FlyingAttribute);

    // Nest AI requests an ordinary landing, then keeps automatic takeoff paused.
    public void HoldGroundForNesting()
    {
        if (entity.World.Side != EnumAppSide.Server || isPlayerControlledFlight) return;
        nestingGroundUntilMs = entity.World.ElapsedMilliseconds + 5000;
        if (IsFlying && !isLanding) BeginLanding();
    }

    public bool IsLanding => isLanding;

    public bool IsAttacking => isAttacking;

    public bool IsPlayerControlledFlight => isPlayerControlledFlight;

    public bool PlayerFlightEnabled => playerFlightEnabled;

    internal bool IsControlledByLocalPlayer =>
        entity.Api is ICoreClientAPI capi &&
        capi.World.Player?.Entity?.MountedOn is { CanControl: true } seat &&
        seat.Entity == entity;

    public float PlayerFlightTurnSpeed => GetSyncedPlayerFlightSetting(PlayerFlightTurnSpeedAttribute, playerFlightTurnSpeed);

    public override string PropertyName() => "flight";

    public override void Initialize(EntityProperties properties, JsonObject attributes)
    {
        base.Initialize(properties, attributes);

        flightSpeed = attributes["flightSpeed"].AsFloat(0.08f);
        verticalSpeed = attributes["verticalSpeed"].AsFloat(0.06f);
        steering = attributes["steering"].AsFloat(0.25f);
        arrivalDistance = attributes["arrivalDistance"].AsFloat(1.25f);
        autoFlight = attributes["autoFlight"].AsBool(true);
        minGroundSeconds = attributes["minGroundSeconds"].AsFloat(22f);
        maxGroundSeconds = attributes["maxGroundSeconds"].AsFloat(48f);
        minFlightSeconds = attributes["minFlightSeconds"].AsFloat(30f);
        maxFlightSeconds = attributes["maxFlightSeconds"].AsFloat(52f);
        takeoffSpeed = attributes["takeoffSpeed"].AsFloat(0.06f);
        landingSpeed = attributes["landingSpeed"].AsFloat(0.035f);
        landingHeight = attributes["landingHeight"].AsFloat(0.15f);
        landingArrivalDistance = attributes["landingArrivalDistance"].AsFloat(0.05f);
        landingAnimation = attributes["landingAnimation"].AsString(null);
        landingAnimationSpeed = attributes["landingAnimationSpeed"].AsFloat(0.7f);
        landingAnimationWeight = attributes["landingAnimationWeight"].AsFloat(30f);
        landingAnimationStartHeight = attributes["landingAnimationStartHeight"].AsFloat(6f);
        landingScanDepth = attributes["landingScanDepth"].AsInt(120);
        failedLandingDescent = attributes["failedLandingDescent"].AsFloat(8f);
        playerFlightEnabled = GetPlayerFlightEnabled(attributes);
        playerFlightSpeed = attributes["playerFlightSpeed"].AsFloat(flightSpeed);
        playerFlightSprintSpeed = attributes["playerFlightSprintSpeed"].AsFloat(playerFlightSpeed);
        playerFlightVerticalSpeed = attributes["playerFlightVerticalSpeed"].AsFloat(verticalSpeed);
        playerFlightTakeoffSpeed = attributes["playerFlightTakeoffSpeed"].AsFloat(takeoffSpeed);
        playerFlightSteering = Math.Max(0, Math.Min(1, attributes["playerFlightSteering"].AsFloat(steering)));
        playerFlightTurnSpeed = Math.Max(0, attributes["playerFlightTurnSpeed"].AsFloat(1f));
        playerFlightLandingHeight = attributes["playerFlightLandingHeight"].AsFloat(1f);
        playerFlightAnimation = attributes["playerFlightAnimation"].AsString("fly");
        playerFlightSprintAnimation = attributes["playerFlightSprintAnimation"].AsString("speedfly");
        playerFlightIdleAnimation = attributes["playerFlightIdleAnimation"].AsString("flyidle");
        playerFlightAscendAnimation = attributes["playerFlightAscendAnimation"].AsString("flyascend");
        playerFlightDescendAnimation = attributes["playerFlightDescendAnimation"].AsString("flydescend");

        if (entity.World.Side == EnumAppSide.Server)
        {
            entity.WatchedAttributes.SetFloat(PlayerFlightSpeedAttribute, playerFlightSpeed);
            entity.WatchedAttributes.SetFloat(PlayerFlightSprintSpeedAttribute, playerFlightSprintSpeed);
            entity.WatchedAttributes.SetFloat(PlayerFlightVerticalSpeedAttribute, playerFlightVerticalSpeed);
            entity.WatchedAttributes.SetFloat(PlayerFlightTakeoffSpeedAttribute, playerFlightTakeoffSpeed);
            entity.WatchedAttributes.SetFloat(PlayerFlightSteeringAttribute, playerFlightSteering);
            entity.WatchedAttributes.SetFloat(PlayerFlightTurnSpeedAttribute, playerFlightTurnSpeed);
            var pathfinder = properties.Server?.Attributes?.GetTreeAttribute("pathfinder");
            float minTurn = Math.Max(0f, (float)(pathfinder?.GetDecimal("minTurnAnglePerSec", 125) ?? 125));
            float maxTurn = Math.Max(minTurn, (float)(pathfinder?.GetDecimal("maxTurnAnglePerSec", 210) ?? 210));
            entity.WatchedAttributes.SetFloat(HoverMinTurnAttribute, minTurn);
            entity.WatchedAttributes.SetFloat(HoverMaxTurnAttribute, maxTurn);
        }

        entity.AfterPhysicsTick += OnAfterPhysicsTick;
    }

    public override void OnEntityDespawn(EntityDespawnData despawn)
    {
        entity.AfterPhysicsTick -= OnAfterPhysicsTick;
        base.OnEntityDespawn(despawn);
    }

    private double MaximumFlightHeight => entity.World.BlockAccessor.MapSizeY * MaximumFlightHeightRatio;

    private double LimitUpwardMotion(double motionY)
    {
        return entity.Pos.Y >= MaximumFlightHeight ? Math.Min(0, motionY) : motionY;
    }

    private void OnAfterPhysicsTick()
    {
        if (entity.World.Side == EnumAppSide.Client && !IsControlledByLocalPlayer) return;
        if (!IsFlying && !clientPlayerFlightActive) return;

        // Catch physics overshoot on both sides without ending flight or blocking descent.
        entity.Pos.Y = Math.Min(entity.Pos.Y, MaximumFlightHeight);
        entity.Pos.Motion.Y = LimitUpwardMotion(entity.Pos.Motion.Y);

        if (!IsFlying || !entity.OnGround) return;

        if (entity.World.Side == EnumAppSide.Server && isPlayerControlledFlight && playerFlightLandingRequested && TryLandPlayerFlight())
        {
            return;
        }

        entity.OnGround = false;
        entity.MarkTagsDirty();
    }


    private bool GetPlayerFlightEnabled(JsonObject attributes)
    {
        bool enabled = attributes["playerFlightEnabled"].AsBool(false);
        Dictionary<string, bool> enabledByType = attributes["playerFlightEnabledByType"].AsObject<Dictionary<string, bool>>(null);
        if (enabledByType == null) return enabled;

        int bestMatchSpecificity = -1;
        foreach (KeyValuePair<string, bool> entry in enabledByType)
        {
            if (!WildcardUtil.Match(entry.Key, entity.Code.Path)) continue;

            int specificity = entry.Key.Replace("*", string.Empty).Length;
            if (specificity <= bestMatchSpecificity) continue;

            bestMatchSpecificity = specificity;
            enabled = entry.Value;
        }

        return enabled;
    }

    public void SetFlying(bool value)
    {
        if (entity.World.Side != EnumAppSide.Server) return;

        entity.WatchedAttributes.SetBool(FlyingAttribute, value);
        if (value)
        {
            entity.OnGround = false;
            entity.MarkTagsDirty();

            return;
        }

        if (!value)
        {
            hasTarget = false;
            isLanding = false;
            landingAnimationStarted = false;
            playerFlightAscending = false;
            playerFlightDescending = false;
            playerFlightSprinting = false;
            playerFlightLandingRequested = false;
            SyncFlightAim(0f, 0f);
            ResetPlayerFlightAnimationPhase();
            ResetPlayerFlightMotion();
            ClearFlightAnimation();
        }
    }

    public void SetPlayerFlightInput(EnumFlightInputAction action, bool active)
    {
        if (action == EnumFlightInputAction.Ascend)
        {
            playerFlightAscending = active;
            if (active)
            {
                playerFlightDescending = false;
                playerFlightLandingRequested = false;
            }
        }
        else if (action == EnumFlightInputAction.Descend)
        {
            playerFlightDescending = active;
            if (active)
            {
                playerFlightAscending = false;
                playerFlightLandingRequested = true;
            }
        }
        else if (action == EnumFlightInputAction.Sprint)
        {
            playerFlightSprinting = active;
            return;
        }
        if (active)
        {
            playerFlightInputUntilMs = entity.World.ElapsedMilliseconds + 150;
        }

    }

    private void UpdatePlayerFlightInputTimeout()
    {
        if (playerFlightInputUntilMs == 0 || entity.World.ElapsedMilliseconds < playerFlightInputUntilMs) return;

        playerFlightInputUntilMs = 0;
        playerFlightAscending = false;
        playerFlightDescending = false;
    }

    public void SetFlightAnimation(string source, string animation, float animationSpeed, float animationWeight = 10f, bool suppressDefaultAnimation = false, float easeInSpeed = 6f, float easeOutSpeed = 6f)
    {
        if (entity.World.Side != EnumAppSide.Server || string.IsNullOrEmpty(source) || string.IsNullOrEmpty(animation)) return;

        entity.WatchedAttributes.SetString(FlightAnimationSourceAttribute, source);
        entity.WatchedAttributes.SetString(FlightAnimationAttribute, animation);
        entity.WatchedAttributes.SetFloat(FlightAnimationSpeedAttribute, animationSpeed);
        entity.WatchedAttributes.SetFloat(FlightAnimationWeightAttribute, animationWeight);
        entity.WatchedAttributes.SetFloat(FlightAnimationEaseInSpeedAttribute, easeInSpeed);
        entity.WatchedAttributes.SetFloat(FlightAnimationEaseOutSpeedAttribute, easeOutSpeed);
        entity.WatchedAttributes.SetBool(FlightAnimationSuppressDefaultAttribute, suppressDefaultAnimation);
    }

    public void ClearFlightAnimation(string source = null)
    {
        if (entity.World.Side != EnumAppSide.Server) return;
        if (!string.IsNullOrEmpty(source) && entity.WatchedAttributes.GetString(FlightAnimationSourceAttribute) != source) return;

        entity.WatchedAttributes.SetString(FlightAnimationSourceAttribute, null);
        entity.WatchedAttributes.SetString(FlightAnimationAttribute, null);
        entity.WatchedAttributes.SetFloat(FlightAnimationSpeedAttribute, 0);
        entity.WatchedAttributes.SetFloat(FlightAnimationWeightAttribute, 0);
        entity.WatchedAttributes.SetFloat(FlightAnimationEaseInSpeedAttribute, 0);
        entity.WatchedAttributes.SetFloat(FlightAnimationEaseOutSpeedAttribute, 0);
        entity.WatchedAttributes.SetBool(FlightAnimationSuppressDefaultAttribute, false);
    }

    public void SetFlightTarget(Vec3d position)
    {
        targetPosition = position.Clone();
        hasTarget = true;
    }

    public void ClearFlightTarget() => hasTarget = false;

    public void StopFlightMotion()
    {
        if (entity.World.Side != EnumAppSide.Server) return;

        hasTarget = false;
        entity.Pos.Motion.X = 0;
        entity.Pos.Motion.Y = 0;
        entity.Pos.Motion.Z = 0;
    }

    public void BeginFlightAttack()
    {
        if (entity.World.Side != EnumAppSide.Server) return;

        isAttacking = true;
        StopFlightMotion();
    }

    public void EndFlightAttack() => isAttacking = false;

    public bool HasReachedTarget => !hasTarget || entity.Pos.XYZ.SquareDistanceTo(targetPosition) <= arrivalDistance * arrivalDistance;

    public override void OnGameTick(float deltaTime)
    {
        if (GriffonHealthState.IsIncapacitated(entity))
        {
            if (entity.World.Side == EnumAppSide.Server)
            {
                if (IsFlying || isPlayerControlledFlight) SetFlying(false);
                hasTarget = false;
            }
            else
            {
                if (clientAnimation != null) entity.AnimManager?.StopAnimation(clientAnimation);
                if (clientFlightTurnAnimation != null) entity.AnimManager?.StopAnimation(clientFlightTurnAnimation);
                if (clientFlightBankAnimation != null) entity.AnimManager?.StopAnimation(clientFlightBankAnimation);
                clientAnimation = null;
                clientFlightTurnAnimation = clientFlightBankAnimation = null;
                entity.AnimManager?.StopAnimation(MountedPitchPose);
                visualPitchDegrees = pilotPitchDegrees = visualTurnDegrees = 0f;
            }
            return;
        }
        if (entity.World.Side == EnumAppSide.Client)
        {
            UpdatePlayerFlightInputTimeout();
            UpdateClientPlayerControlledFlight(deltaTime);
            bool mountedFlightVisuals = clientPlayerFlightActive ||
                (IsFlying && entity.WatchedAttributes.GetString(FlightAnimationSourceAttribute) == "mountedflight");
            if (mountedFlightVisuals) SuppressClientGaitAnimation();

            UpdateClientFlightAnimation();
            UpdateClientFlightAimAnimation(mountedFlightVisuals, deltaTime);
            return;
        }

        UpdatePlayerFlightInputTimeout();

        if (TryUpdatePlayerControlledFlight(deltaTime)) return;

        UpdateAutomaticFlightState();

        if (isLanding)
        {
            UpdateLanding();
            return;
        }

        if (!IsFlying || !hasTarget) return;

        ApplyFlightMovement(verticalSpeed, arrivalDistance);
    }

    private void ApplyFlightMovement(float currentVerticalSpeed, float currentArrivalDistance)
    {

        Vec3d delta = targetPosition.SubCopy(entity.Pos.XYZ);
        double distanceSquared = delta.X * delta.X + delta.Y * delta.Y + delta.Z * delta.Z;
        if (distanceSquared <= currentArrivalDistance * currentArrivalDistance)
        {
            hasTarget = false;
            entity.Pos.Motion.X = 0;
            entity.Pos.Motion.Y = 0;
            entity.Pos.Motion.Z = 0;
            return;
        }

        delta.Normalize();
        UpdateFlightFacing(delta);
        entity.Pos.Motion.X += (delta.X * flightSpeed - entity.Pos.Motion.X) * steering;
        entity.Pos.Motion.Z += (delta.Z * flightSpeed - entity.Pos.Motion.Z) * steering;
        entity.Pos.Motion.Y = LimitUpwardMotion(entity.Pos.Motion.Y + (delta.Y * currentVerticalSpeed - entity.Pos.Motion.Y) * steering);
    }

    private bool TryUpdatePlayerControlledFlight(float deltaTime)
    {
        if (!playerFlightEnabled || entity.GetInterface<IMountable>() is not IMountable mountable || !mountable.IsBeingControlled())
        {
            if (isPlayerControlledFlight)
            {
                isPlayerControlledFlight = false;
                mountedFlightAnimation = null;
                ClearFlightAnimation("mountedflight");
                SyncFlightAim(0f, 0f);
                playerFlightAscending = false;
                playerFlightDescending = false;
                playerFlightSprinting = false;
                ResetPlayerFlightAnimationPhase();
                ResetPlayerFlightMotion();

                if (IsFlying && entity.Alive)
                {
                    BeginLanding();
                }
            }

            return false;
        }

        isPlayerControlledFlight = true;

        UpdatePlayerControlledFlight(mountable.ControllingControls, deltaTime);
        return true;
    }

    private void UpdatePlayerControlledFlight(EntityControls controls, float deltaTime)
    {
        if (controls == null) return;

        bool jumping = playerFlightAscending;
        bool sneaking = playerFlightDescending;
        bool sprinting = playerFlightSprinting || controls.Sprint;

        if (!IsFlying)
        {
            SyncFlightAim(0f, 0f);
            mountedFlightAnimation = null;
            ClearFlightAnimation("mountedflight");
            ResetPlayerFlightAnimationPhase();
            if (!jumping) return;

            isLanding = false;
            hasTarget = false;
            landingAnimationStarted = false;
            nextStateChangeMs = 0;
            SetFlying(true);
            entity.Pos.Motion.Y = LimitUpwardMotion(Math.Max(entity.Pos.Motion.Y, GetPlayerFlightTakeoffSpeed()));
        }

        isLanding = false;
        hasTarget = false;

        if (sneaking && TryLandPlayerFlight()) return;

        bool diving = ApplyMountedMovement(controls, deltaTime);
        bool recovering = !diving && (diveCharge > 0 || diveForwardSpeed > GetPlayerFlightSpeed());
        bool moving = controls.Forward && !controls.Backward;
        bool descendingForward = moving && (sneaking || flightAimY < -0.08f);

        if (jumping || descendingForward || flightAimY > 0.15f || recovering || !moving)
        {
            ResetPlayerFlightAnimationPhase();
        }

        SyncFlightAim(flightTurnError, pilotPitchDegrees);

        string animation = diving ? "flightdive"
            : pullingOut ? "glide"
            : jumping || (!sneaking && flightAimY > 0.15f) ? playerFlightAscendAnimation
            : recovering || descendingForward ? "glide"
            : sneaking ? playerFlightDescendAnimation
            : moving ? GetPlayerFlightCruiseAnimation(sprinting)
            : playerFlightIdleAnimation;
        if (animation == mountedFlightAnimation) return;

        mountedFlightAnimation = animation;
        SetFlightAnimation("mountedflight", animation, animation == playerFlightAscendAnimation ? 1.15f : 1f, 10f, true,
            easeInSpeed: pullingOut ? 10f : 6f, easeOutSpeed: diving ? 10f : 6f);
    }

    private string GetPlayerFlightCruiseAnimation(bool sprinting)
    {
        long now = entity.World.ElapsedMilliseconds;
        if (playerFlightPhaseUntilMs == 0 || sprinting != playerFlightCruiseSprinting)
        {
            playerFlightGliding = false;
            playerFlightCruiseSprinting = sprinting;
            playerFlightPhaseUntilMs = now + PlayerFlightFlapDurationMs;
        }
        else if (now >= playerFlightPhaseUntilMs)
        {
            playerFlightGliding = !playerFlightGliding;
            playerFlightPhaseUntilMs = now + (playerFlightGliding ? PlayerFlightGlideDurationMs : PlayerFlightFlapDurationMs);
        }

        return playerFlightGliding ? "glide" : sprinting ? playerFlightSprintAnimation : playerFlightAnimation;
    }

    private void ResetPlayerFlightAnimationPhase()
    {
        playerFlightGliding = false;
        playerFlightCruiseSprinting = false;
        playerFlightPhaseUntilMs = 0;
    }

    private void ResetPlayerFlightMotion()
    {
        tuckedDive = pullingOut = false;
        mountedFlightThrust.Set(0, 0, 0);
        diveCharge = 0f;
        diveForwardSpeed = 0f;

        if (entity is EntityAgent agent)
        {
            agent.Controls.WalkVector.Set(0, 0, 0);
        }
    }

    private float GetPlayerFlightSpeed() => GetSyncedPlayerFlightSetting(PlayerFlightSpeedAttribute, playerFlightSpeed);

    private float GetPlayerFlightSprintSpeed() => GetSyncedPlayerFlightSetting(PlayerFlightSprintSpeedAttribute, playerFlightSprintSpeed);

    private float GetPlayerFlightVerticalSpeed() => GetSyncedPlayerFlightSetting(PlayerFlightVerticalSpeedAttribute, playerFlightVerticalSpeed);

    private float GetPlayerFlightTakeoffSpeed() => GetSyncedPlayerFlightSetting(PlayerFlightTakeoffSpeedAttribute, playerFlightTakeoffSpeed);

    private float GetPlayerFlightSteering() => GetSyncedPlayerFlightSetting(PlayerFlightSteeringAttribute, playerFlightSteering);

    private float GetSyncedPlayerFlightSetting(string attribute, float fallback)
    {
        return entity.World.Side == EnumAppSide.Client ? entity.WatchedAttributes.GetFloat(attribute, fallback) : fallback;
    }

    // The pose tracks aim in hover too; only forward input supplies directional thrust.
    private float flightAimY;
    private float flightTurnError;
    private float pilotYawRate;

    private const string HoverMinTurnAttribute = "feverstonewilds:hoverMinTurnDegrees";
    private const string HoverMaxTurnAttribute = "feverstonewilds:hoverMaxTurnDegrees";

    internal void UpdatePilotHeading(EntityControls controls, Vec3f look, float aimYaw, float dt)
    {
        pilotPitchDegrees = controls != null && look != null
            ? Math.Clamp(MathF.Asin(Math.Clamp(look.Y, -1f, 1f)) * GameMath.RAD2DEG, -MaximumFlightPitchDegrees, MaximumFlightPitchDegrees)
            : 0f;
        flightTurnError = 0f;
        if (controls == null || look == null)
        {
            pilotYawRate = 0f;
            return;
        }

        // Camera yaw remains defined even when the pilot looks straight up or down.
        float error = GameMath.AngleRadDistance(entity.Pos.Yaw, aimYaw);
        if (Math.Abs(error) < 0.005f)
        {
            pilotYawRate = 0f;
            return;
        }

        float response = PlayerFlightTurnSpeed;
        dt = Math.Clamp(dt, 0f, 0.25f);
        if (!controls.Forward || controls.Backward)
        {
            float minRate = entity.WatchedAttributes.GetFloat(HoverMinTurnAttribute, 125f);
            float maxRate = entity.WatchedAttributes.GetFloat(HoverMaxTurnAttribute, 210f);
            float stepDegrees = HoverTurnStep(error * GameMath.RAD2DEG, minRate, maxRate, response, dt);
            entity.Pos.Yaw = GameMath.Mod(entity.Pos.Yaw + stepDegrees * GameMath.DEG2RAD, GameMath.TWOPI);
            pilotYawRate = 0f;
            flightTurnError = error;
            return;
        }
        float limit = 0.9f * response;
        float targetRate = Math.Clamp(error * 1.8f * response, -limit, limit);
        if (pilotYawRate * error < 0f) pilotYawRate = 0f;
        pilotYawRate += (targetRate - pilotYawRate) * (1f - MathF.Exp(-5f * dt));
        float step = MathF.CopySign(Math.Min(Math.Abs(error), Math.Abs(pilotYawRate) * dt), error);
        entity.Pos.Yaw = GameMath.Mod(entity.Pos.Yaw + step, GameMath.TWOPI);
        flightTurnError = error;
    }

    private static float HoverTurnStep(float errorDegrees, float minRate, float maxRate, float speed, float dt)
    {
        float rate = minRate + (maxRate - minRate) * Math.Clamp(Math.Abs(errorDegrees) / 180f, 0f, 1f);
        return MathF.CopySign(Math.Min(Math.Abs(errorDegrees), rate * speed * dt), errorDegrees);
    }
    private float diveCharge;
    private bool tuckedDive;
    private bool pullingOut;
    private float divePitchExtreme;
    private float diveForwardSpeed;
    private readonly Vec3d mountedFlightThrust = new Vec3d();

    private bool ApplyMountedMovement(EntityControls controls, float deltaTime)
    {
        bool sprint = playerFlightSprinting || controls.Sprint;
        float dt = Math.Clamp(deltaTime, 0f, 0.25f);
        var pilot = entity.GetInterface<IMountable>()?.Seats?.FirstOrDefault(seat => seat.CanControl && seat.Passenger is EntityPlayer)?.Passenger;
        bool forward = controls.Forward && !controls.Backward;
        var look = entity.Api is ICoreClientAPI client && IsControlledByLocalPlayer
            ? EntityPos.GetViewVector(client.Input.MousePitch, client.Input.MouseYaw)
            : pilot?.Pos.GetViewVector();
        flightAimY = forward && look != null ? Math.Clamp(look.Y, -1f, 1f) : 0f;
        if (entity.World.Side == EnumAppSide.Server && pilot != null) UpdatePilotHeading(controls, look, pilot.Pos.Yaw, dt);

        float aimPitch = MathF.Asin(flightAimY);
        UpdateDivePhase(aimPitch, forward && !playerFlightAscending && !playerFlightDescending &&
            !entity.OnGround && !entity.CollidedVertically);
        bool diving = tuckedDive;
        float cruise = GetPlayerFlightSpeed();
        float fast = Math.Max(cruise, GetPlayerFlightSprintSpeed());
        float vertical = GetPlayerFlightVerticalSpeed();
        diveCharge = Math.Clamp(diveCharge + dt * (diving ? 0.4f : playerFlightAscending || !forward ? -0.8f : -0.35f), 0f, 1f);

        float speed = forward ? (sprint ? fast : cruise) : 0f;
        if (diving)
        {
            diveForwardSpeed = speed + (1.6f * fast - speed) * diveCharge;
        }
        else
        {
            float brakingRate = playerFlightAscending || !forward ? 1.2f : 0.55f;
            diveForwardSpeed = Math.Max(0f, diveForwardSpeed - fast * brakingRate * dt);
        }
        if (diveForwardSpeed > 0f) speed = Math.Max(speed, diveForwardSpeed);
        // Cruise and sprint are tuned as inputs to the engine's air acceleration.
        // Project that same thrust along the aim vector, including at the poles.
        float horizontal = speed * MathF.Sqrt(Math.Max(0f, 1f - flightAimY * flightAimY));
        float steering = Math.Clamp(GetPlayerFlightSteering(), 0f, 1f);
        mountedFlightThrust.X += (Math.Sin(entity.Pos.Yaw) * horizontal - mountedFlightThrust.X) * steering;
        mountedFlightThrust.Z += (Math.Cos(entity.Pos.Yaw) * horizontal - mountedFlightThrust.Z) * steering;
        if (forward && !playerFlightAscending && !playerFlightDescending)
        {
            if (pullingOut)
            {
                bool aligned = BendDiveVelocity(entity.Pos.Motion, aimPitch, entity.Pos.Yaw, dt);
                mountedFlightThrust.Y = speed * flightAimY;
                if (aligned && aimPitch >= -30f * GameMath.DEG2RAD) pullingOut = false;
            }
            else mountedFlightThrust.Y += (speed * flightAimY - mountedFlightThrust.Y) * steering;
            mountedFlightThrust.Y = LimitUpwardMotion(mountedFlightThrust.Y);
        }
        else
        {
            mountedFlightThrust.Y = 0;
            entity.Pos.Motion.Y = LimitUpwardMotion(playerFlightAscending ? vertical : playerFlightDescending ? -vertical : 0f);
        }
        if (entity is EntityAgent agent) agent.Controls.WalkVector.Set(mountedFlightThrust);
        return diving;
    }

    private void UpdateDivePhase(float pitch, bool canDive)
    {
        if (!canDive)
        {
            tuckedDive = pullingOut = false;
            return;
        }
        if (tuckedDive)
        {
            divePitchExtreme = Math.Min(divePitchExtreme, pitch);
            if (pitch - divePitchExtreme < 3f * GameMath.DEG2RAD) return;
            tuckedDive = false;
            pullingOut = true;
            divePitchExtreme = pitch;
        }
        if (pullingOut)
        {
            divePitchExtreme = Math.Max(divePitchExtreme, pitch);
            if (divePitchExtreme - pitch < 5f * GameMath.DEG2RAD) return;
            pullingOut = false;
        }
        if (pitch < -35f * GameMath.DEG2RAD)
        {
            tuckedDive = true;
            divePitchExtreme = pitch;
        }
    }

    // Wing lift rotates the current velocity in its vertical plane. Keeping its
    // length and horizontal heading gives a fast glide without a yaw impulse.
    private static bool BendDiveVelocity(Vec3d motion, float aimPitch, float yaw, float dt)
    {
        double horizontal = Math.Sqrt(motion.X * motion.X + motion.Z * motion.Z);
        double pitch = Math.Atan2(motion.Y, horizontal);
        double speed = motion.Length();
        if (pitch >= aimPitch || speed < 1e-8) return true;
        double heading = horizontal > speed * 0.001 ? Math.Atan2(motion.X, motion.Z) : yaw;
        double next = Math.Min(aimPitch, pitch + 150 * GameMath.DEG2RAD * dt);
        double planarSpeed = speed * Math.Cos(next);
        motion.Set(planarSpeed * Math.Sin(heading), speed * Math.Sin(next), planarSpeed * Math.Cos(heading));
        return next >= aimPitch;
    }

    private bool TryLandPlayerFlight()
    {
        if (entity.World.Side != EnumAppSide.Server) return false;

        if (TryFindLandingPosition(out Vec3d landingPosition) != EnumLandingSearchResult.Found) return false;

        double groundSurfaceY = landingPosition.Y - landingHeight;
        double heightAboveGround = entity.Pos.Y - groundSurfaceY;
        if (heightAboveGround < 0 || heightAboveGround > playerFlightLandingHeight) return false;

        entity.Pos.Y = groundSurfaceY;
        entity.Pos.Motion.Y = 0;
        SetFlying(false);
        entity.OnGround = true;
        entity.MarkTagsDirty();
        return true;
    }

    private void UpdateClientPlayerControlledFlight(float deltaTime)
    {
        if (!playerFlightEnabled || !IsControlledByLocalPlayer ||
            entity.GetInterface<IMountable>()?.ControllingControls is not EntityControls controls)
        {
            EndClientPlayerControlledFlight();
            return;
        }

        if (!IsFlying && !playerFlightAscending)
        {
            EndClientPlayerControlledFlight();
            return;
        }

        clientPlayerFlightActive = true;
        ApplyMountedMovement(controls, deltaTime);
    }

    private void EndClientPlayerControlledFlight()
    {
        if (!clientPlayerFlightActive) return;

        clientPlayerFlightActive = false;
        tuckedDive = pullingOut = false;
        diveCharge = 0f;
        diveForwardSpeed = 0f;
        if (IsControlledByLocalPlayer) ResetPlayerFlightMotion();
    }

    private void SyncFlightAim(float radians, float pitchDegrees)
    {
        int degrees = (int)MathF.Round(radians * GameMath.RAD2DEG);
        if (entity.WatchedAttributes.GetInt(MountedFlightTurnAttribute) != degrees)
            entity.WatchedAttributes.SetInt(MountedFlightTurnAttribute, degrees);
        int pitch = (int)MathF.Round(pitchDegrees);
        if (entity.WatchedAttributes.GetInt(MountedFlightPitchAttribute) != pitch)
            entity.WatchedAttributes.SetInt(MountedFlightPitchAttribute, pitch);
    }

    private void UpdateClientFlightAimAnimation(bool mounted, float dt)
    {
        if (entity.AnimManager == null) return;
        float target = clientPlayerFlightActive
            ? flightTurnError * GameMath.RAD2DEG
            : entity.WatchedAttributes.GetInt(MountedFlightTurnAttribute);
        visualTurnDegrees = mounted
            ? visualTurnDegrees + (target - visualTurnDegrees) * (1f - MathF.Exp(-16f * dt))
            : 0f;

        float targetPitch = clientPlayerFlightActive ? pilotPitchDegrees : entity.WatchedAttributes.GetInt(MountedFlightPitchAttribute);
        targetPitch = Math.Clamp(targetPitch, -MaximumFlightPitchDegrees, MaximumFlightPitchDegrees);
        bool openingWings = targetPitch > visualPitchDegrees && visualPitchDegrees < -5f &&
            (pullingOut || clientAnimation == "glide");
        float pitchRate = openingWings ? 150f : 45f;
        float step = (targetPitch - visualPitchDegrees) * (1f - MathF.Exp(-(openingWings ? 8f : 4f) * dt));
        visualPitchDegrees = mounted ? visualPitchDegrees + Math.Clamp(step, -pitchRate * dt, pitchRate * dt) : 0f;
        UpdateClientPitchPose(mounted);

        float angle = Math.Abs(visualTurnDegrees);
        bool left = visualTurnDegrees > 0;
        // The existing neck and skull keys together describe about 29 degrees.
        float headAmount = Math.Min(angle / 29f, 0.75f);
        float bankAmount = MountedBankAmount(angle);
        UpdateClientFlightPose(ref clientFlightTurnAnimation, left ? "mounted-look-left" : "mounted-look-right", headAmount);
        UpdateClientFlightPose(ref clientFlightBankAnimation, left ? "mounted-bank-left" : "mounted-bank-right", bankAmount);
    }

    private static float MountedBankAmount(float headingErrorDegrees)
    {
        // Give the beak the first ten degrees, then ease into the 30-degree bank.
        float t = Math.Clamp((headingErrorDegrees - 10f) / 50f, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private void UpdateClientPitchPose(bool mounted)
    {
        var manager = entity.AnimManager;
        if (!mounted)
        {
            if (manager.ActiveAnimationsByAnimCode.ContainsKey(MountedPitchPose)) manager.StopAnimation(MountedPitchPose);
            return;
        }
        float frame = LevelPitchFrame + visualPitchDegrees;
        if (!manager.ActiveAnimationsByAnimCode.ContainsKey(MountedPitchPose))
        {
            if (!entity.Properties.Client.AnimationsByMetaCode.TryGetValue(MountedPitchPose, out var configured)) return;
            var pose = configured.Clone();
            pose.ClientSide = true;
            pose.StartFrameOnce = frame;
            // Zero speed disables blend calculation in pre.5. Keep playback below
            // a hundredth of a degree per tick while selecting the frame by aim.
            pose.AnimationSpeed = 0.005f;
            pose.EaseInSpeed = pose.EaseOutSpeed = 3200f;
            manager.StartAnimation(pose);
        }
        var state = manager.Animator?.GetAnimationState(MountedPitchPose);
        if (state != null) state.CurrentFrame = frame;
    }

    private void UpdateClientFlightPose(ref string activeCode, string code, float amount)
    {
        var manager = entity.AnimManager;
        if (activeCode != null && (activeCode != code || amount < 0.002f))
        {
            manager.StopAnimation(activeCode);
            activeCode = null;
        }
        if (amount < 0.002f || !entity.Properties.Client.AnimationsByMetaCode.TryGetValue(code, out var configured)) return;

        if (!manager.ActiveAnimationsByAnimCode.TryGetValue(configured.Animation, out var active) ||
            active.Code != code || !active.ClientSide)
        {
            var animation = configured.Clone();
            animation.ClientSide = true;
            // The steering fraction drives this pose while it is active.
            animation.EaseInSpeed = 0f;
            animation.WeightCapFactor = 1f;
            manager.StartAnimation(animation);
        }
        activeCode = code;
        var state = manager.Animator?.GetAnimationState(configured.Animation);
        if (state != null) state.EasingFactor = amount;
    }

    private void SuppressClientGaitAnimation()
    {
        var manager = entity.AnimManager;
        if (manager == null) return;

        manager.StopAnimation("gait");
        manager.StopAnimation("idle");
        manager.StopAnimation("walk");
        manager.StopAnimation("walkback");
        manager.StopAnimation("trot");
        manager.StopAnimation("sprint");
        manager.StopAnimation("run");
        manager.StopAnimation("swim");
        manager.StopAnimation("jump");
    }

    private void UpdateFlightFacing(Vec3d direction)
    {
        entity.Pos.Pitch = 0;
        if (direction.X * direction.X + direction.Z * direction.Z < 0.0001) return;

        float targetYaw = (float)Math.Atan2(direction.X, direction.Z);
        float yawDelta = GameMath.AngleRadDistance(entity.Pos.Yaw, targetYaw);
        entity.Pos.Yaw = GameMath.NormaliseAngleRad(entity.Pos.Yaw + yawDelta * steering);
    }

    private void UpdateAutomaticFlightState()
    {
        if (entity.World.ElapsedMilliseconds < nestingGroundUntilMs)
        {
            nextStateChangeMs = 0;
            return;
        }
        if (!autoFlight) return;

        if (!entity.Alive)
        {
            if (IsFlying) SetFlying(false);
            return;
        }

        if (isLanding) return;

        // A tamed mount remains grounded when nobody is controlling it.
        if (playerFlightEnabled && entity.GetInterface<IMountable>() != null) return;

        long now = entity.World.ElapsedMilliseconds;

        if (IsFlying)
        {
            if (nextStateChangeMs == 0)
            {
                ScheduleNextStateChange(now, minFlightSeconds, maxFlightSeconds);
            }
            else if (now >= nextStateChangeMs)
            {
                BeginLanding();
            }

            return;
        }

        if (!entity.OnGround) return;

        if (nextStateChangeMs == 0)
        {
            ScheduleNextStateChange(now, minGroundSeconds, maxGroundSeconds);
        }
        else if (now >= nextStateChangeMs)
        {
            SetFlying(true);
            entity.Pos.Motion.Y = LimitUpwardMotion(Math.Max(entity.Pos.Motion.Y, takeoffSpeed));
            ScheduleNextStateChange(now, minFlightSeconds, maxFlightSeconds);
        }
    }

    private void ScheduleNextStateChange(long now, float minimumSeconds, float maximumSeconds)
    {
        float minimum = Math.Max(0, minimumSeconds);
        float maximum = Math.Max(minimum, maximumSeconds);
        float durationSeconds = minimum + (maximum - minimum) * (float)entity.World.Rand.NextDouble();
        nextStateChangeMs = now + (long)(durationSeconds * 1000);
    }

    private void BeginLanding()
    {
        isLanding = true;
        hasTarget = false;
        landingAnimationStarted = false;
    }

    private void UpdateLanding()
    {
        StartLandingAnimation();

        EnumLandingSearchResult landingSearchResult = TryFindLandingPosition(out Vec3d landingPosition);
        if (landingSearchResult != EnumLandingSearchResult.Found)
        {
            ClearFlightAnimation("flightlanding");
            isLanding = false;
            landingAnimationStarted = false;

            if (landingSearchResult == EnumLandingSearchResult.Water)
            {
                // Keep altitude over water rather than descending toward the lakebed.
                double angle = entity.World.Rand.NextDouble() * GameMath.TWOPI;
                SetFlightTarget(new Vec3d(entity.Pos.X + Math.Cos(angle) * failedLandingDescent, entity.Pos.Y, entity.Pos.Z + Math.Sin(angle) * failedLandingDescent));
            }
            else
            {
                // Descend a short distance so the next landing search can check lower terrain.
                SetFlightTarget(new Vec3d(entity.Pos.X, Math.Max(0.5, entity.Pos.Y - failedLandingDescent), entity.Pos.Z));
            }

            SetFlightAnimation("flightfallback", "fly", 1f);
            ScheduleNextStateChange(entity.World.ElapsedMilliseconds, minFlightSeconds, maxFlightSeconds);
            return;
        }

        SetFlightTarget(landingPosition);
        if (IsAtFlightTarget(landingArrivalDistance))
        {
            SetFlying(false);
            nextStateChangeMs = 0;
            return;
        }

        ApplyFlightMovement(landingSpeed, landingArrivalDistance);
    }

    private EnumLandingSearchResult TryFindLandingPosition(out Vec3d landingPosition)
    {
        BlockPos groundPos = entity.Pos.AsBlockPos.Copy();
        groundPos.Y--;
        int minimumY = Math.Max(0, groundPos.Y - Math.Max(1, landingScanDepth));

        for (; groundPos.Y >= minimumY; groundPos.Y--)
        {
            Block block = entity.World.BlockAccessor.GetBlock(groundPos);
            if (block.Id == 0 || block.IsLiquid() || !block.SideIsSolid(groundPos, BlockFacing.UP.Index)) continue;

            BlockPos landingBlockPos = groundPos.Copy();
            landingBlockPos.Y++;
            Block landingBlock = entity.World.BlockAccessor.GetBlock(landingBlockPos);
            if (landingBlock.IsLiquid())
            {
                landingPosition = null;
                return EnumLandingSearchResult.Water;
            }

            landingPosition = new Vec3d(entity.Pos.X, groundPos.Y + 1 + landingHeight, entity.Pos.Z);
            return EnumLandingSearchResult.Found;
        }

        landingPosition = null;
        return EnumLandingSearchResult.NoValidGround;
    }

    private bool IsAtFlightTarget(float currentArrivalDistance)
    {
        return hasTarget && entity.Pos.XYZ.SquareDistanceTo(targetPosition) <= currentArrivalDistance * currentArrivalDistance;
    }

    private void StartLandingAnimation()
    {
        if (landingAnimationStarted || string.IsNullOrEmpty(landingAnimation)) return;

        SetFlightAnimation("flightlanding", landingAnimation, landingAnimationSpeed, landingAnimationWeight, true);
        landingAnimationStarted = true;
    }

    private void UpdateClientFlightAnimation()
    {
        string source = entity.WatchedAttributes.GetString(FlightAnimationSourceAttribute);
        string animation = entity.WatchedAttributes.GetString(FlightAnimationAttribute);
        float animationSpeed = entity.WatchedAttributes.GetFloat(FlightAnimationSpeedAttribute, 1f);
        float animationWeight = entity.WatchedAttributes.GetFloat(FlightAnimationWeightAttribute, 10f);
        float animationEaseInSpeed = entity.WatchedAttributes.GetFloat(FlightAnimationEaseInSpeedAttribute, 6f);
        float animationEaseOutSpeed = entity.WatchedAttributes.GetFloat(FlightAnimationEaseOutSpeedAttribute, 6f);
        bool suppressDefaultAnimation = entity.WatchedAttributes.GetBool(FlightAnimationSuppressDefaultAttribute);

        var manager = entity.AnimManager;
        if (manager == null) return;

        bool hasFlightAnimation = !string.IsNullOrEmpty(source) && !string.IsNullOrEmpty(animation);
        if (source == clientAnimationSource && animation == clientAnimation && animationSpeed == clientAnimationSpeed &&
            animationWeight == clientAnimationWeight && animationEaseInSpeed == clientAnimationEaseInSpeed &&
            animationEaseOutSpeed == clientAnimationEaseOutSpeed && suppressDefaultAnimation == clientAnimationSuppressDefault &&
            (!hasFlightAnimation || (manager.ActiveAnimationsByAnimCode.TryGetValue(animation, out var active) &&
                active.ClientSide && active.Code == source)))
        {
            return;
        }

        if (!string.IsNullOrEmpty(clientAnimation) &&
            manager.ActiveAnimationsByAnimCode.TryGetValue(clientAnimation, out var previous) &&
            previous.ClientSide && previous.Code == clientAnimationSource)
        {
            manager.StopAnimation(clientAnimation);
            manager.AnimationsDirty = true;
        }

        if (hasFlightAnimation)
        {
            manager.StartAnimation(new AnimationMetaData
            {
                Animation = animation,
                Code = source,
                AnimationSpeed = animationSpeed,
                Weight = animationWeight,
                BlendMode = EnumAnimationBlendMode.Average,
                EaseInSpeed = animationEaseInSpeed,
                EaseOutSpeed = animationEaseOutSpeed,
                SuppressDefaultAnimation = suppressDefaultAnimation,
                ClientSide = true
            });
        }

        clientAnimationSource = source;
        clientAnimation = animation;
        clientAnimationSpeed = animationSpeed;
        clientAnimationWeight = animationWeight;
        clientAnimationEaseInSpeed = animationEaseInSpeed;
        clientAnimationEaseOutSpeed = animationEaseOutSpeed;
        clientAnimationSuppressDefault = suppressDefaultAnimation;
    }
}
