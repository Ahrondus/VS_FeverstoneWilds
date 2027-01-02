using System;
using FeverstoneWilds.Commands;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace FeverstoneWilds;

// Server-owned pairs are transient: unloading either animal releases both partners.
public class FSWildsInteractions : EntityBehavior
{
    FSWildsInteractions partner;
    EntityBehaviorTaskAI taskAi;
    bool leader;
    bool playing;
    long nextSearch;
    long startedAt;
    long animationEndsAt;
    float searchTimer;
    float repathTimer;
    string commandAtStart;
    float searchRange;
    float minDist;
    float minVerDist;
    float moveSpeed;
    int durationMs;
    float priorityForCancel;
    int pairVersion;
    string animation;
    const float ArrivalTolerance = 0.15f;

    // RepulseAgents compares squared distance against the sum of these radii squared.
    // Never ask the bulls to approach closer than their physics allows.
    double PairSpacing(FSWildsInteractions other) => Math.Max(
        (entity.SelectionBox.XSize + other.entity.SelectionBox.XSize) / 2 + Math.Min(minDist, other.minDist) / 2,
        Math.Max((entity.CollisionBox.XSize + other.entity.CollisionBox.XSize) / 2,
            Math.Sqrt(entity.touchDistanceSq + other.entity.touchDistanceSq)) + 0.1);

    public FSWildsInteractions(Entity entity) : base(entity) { }
    public override string PropertyName() => "fswildsinteractions";

    public override void Initialize(EntityProperties properties, JsonObject attributes)
    {
        base.Initialize(properties, attributes);
        searchRange = attributes["searchRange"].AsFloat(8);
        minDist = attributes["minDist"].AsFloat(2f);
        minVerDist = attributes["minVerDist"].AsFloat(1f);
        moveSpeed = attributes["movespeed"].AsFloat(0.015f);
        durationMs = attributes["minduration"].AsInt(3000);
        priorityForCancel = attributes["priorityForCancel"].AsFloat(1.5f);
        animation = attributes["animation"].AsString("horn-lock");
    }

    public override void AfterInitialized(bool onFirstSpawn)
    {
        base.AfterInitialized(onFirstSpawn);
        if (entity.World.Side != EnumAppSide.Server) return;
        taskAi = entity.GetBehavior<EntityBehaviorTaskAI>();
        if (taskAi != null)
        {
            taskAi.TaskManager.OnShouldExecuteTask += AllowTask;
            taskAi.TaskManager.OnExecuteTask += BeforeTaskStarts;
        }
        ScheduleNext();
    }

    // Like vanilla's PriorityForCancel comparison, only strictly higher priorities
    // can interrupt. Apply across slots because this behavior coordinates two bulls.
    bool AllowTask(IAiTask task) => partner == null || task.Priority > priorityForCancel;

    bool BeforeTaskStarts(IAiTask task, IAiTask previous)
    {
        if (!AllowTask(task)) return false;
        // Only cancel for a task that actually starts, not a candidate considered
        // by ShouldExecute; release movement before the interrupting task begins.
        if (partner != null) EndPair();
        return true;
    }

    string CommandState() => entity.WatchedAttributes.GetString("fswCompanionOwnerUid", "") + ":"
        + entity.WatchedAttributes.GetInt("fswCompanionMoveMode") + ":"
        + entity.WatchedAttributes.GetInt("fswCompanionStance", 1);

    bool Eligible()
    {
        if (!(entity is EntityAgent agent) || taskAi == null || !entity.Alive || entity.ShouldDespawn
            || entity.World.GetEntityById(entity.EntityId) != entity
            || entity.Code.Domain != "feverstonewilds"
            || (entity.Code.Path != "bison-wild-male" && entity.Code.Path != "bison-tamed-male")
            || !agent.OnGround || agent.Swimming || FSWildsBehavior.IsMounted(entity)
            || entity.WatchedAttributes.GetInt("healthState") != 0
            || entity.AnimManager.IsAnimationActive("attack", "sleep", "sit")
            || entity.WatchedAttributes.GetLong("fswCompanionCombatTargetUntil") > entity.World.ElapsedMilliseconds)
            return false;
        return string.IsNullOrEmpty(entity.WatchedAttributes.GetString("fswCompanionOwnerUid"))
            || entity.WatchedAttributes.GetInt("fswCompanionMoveMode") == 2;
    }

    public override void OnGameTick(float dt)
    {
        if (entity.World.Side != EnumAppSide.Server) return;
        if (partner != null)
        {
            if (leader) UpdatePair(dt);
            return;
        }
        searchTimer += dt;
        if (searchTimer < 0.5f || entity.World.ElapsedMilliseconds < nextSearch) return;
        searchTimer = 0;
        if (!Eligible()) return;
        var other = entity.World.GetNearestEntity(entity.Pos.XYZ, searchRange, 1,
            candidate => candidate.EntityId != entity.EntityId
                && candidate.GetBehavior<FSWildsInteractions>() is FSWildsInteractions interaction
                && interaction.partner == null && interaction.nextSearch <= entity.World.ElapsedMilliseconds
                && interaction.Eligible())?.GetBehavior<FSWildsInteractions>();
        if (other == null) return;

        // Stop current tasks before reserving the pair; no combat damage is ever sent.
        taskAi.TaskManager.StopTasks();
        other.taskAi.TaskManager.StopTasks();
        partner = other;
        other.partner = this;
        leader = true;
        other.leader = false;
        commandAtStart = CommandState();
        other.commandAtStart = other.CommandState();
        startedAt = entity.World.ElapsedMilliseconds;
        pairVersion++;
        repathTimer = 1;
    }

    void UpdatePair(float dt)
    {
        var other = partner;
        if (!Eligible() || !other.Eligible() || entity.Pos.Dimension != other.entity.Pos.Dimension
            || CommandState() != commandAtStart || other.CommandState() != other.commandAtStart
            || Math.Abs(entity.Pos.Y - other.entity.Pos.Y) > 0.75)
        {
            EndPair();
            return;
        }
        double dx = other.entity.Pos.X - entity.Pos.X;
        double dz = other.entity.Pos.Z - entity.Pos.Z;
        double distance = Math.Sqrt(dx * dx + dz * dz);
        double pairSpacing = PairSpacing(other);
        Face(other);
        other.Face(this);
        if (playing)
        {
            Halt();
            other.Halt();
            Face(other);
            other.Face(this);
            if (distance > pairSpacing + 0.85 || entity.World.ElapsedMilliseconds >= animationEndsAt) EndPair();
            return;
        }
        if (entity.World.ElapsedMilliseconds - startedAt > 15000)
        {
            EndPair();
            return;
        }
        // Both bulls must pass vanilla's reach check, with no wall between them.
        if (InReach(other) && other.InReach(this) && HasDirectContact(other))
        {
            Halt();
            other.Halt();
            Face(other);
            other.Face(this);
            // Both animation starts occur in the same server tick and replicate normally.
            playing = other.playing = true;
            animationEndsAt = entity.World.ElapsedMilliseconds + durationMs;
            entity.StartAnimation(animation);
            other.entity.StartAnimation(animation);
            return;
        }
        repathTimer += dt;
        if (repathTimer < 1) return;
        repathTimer = 0;
        double midX = (entity.Pos.X + other.entity.Pos.X) / 2;
        double midZ = (entity.Pos.Z + other.entity.Pos.Z) / 2;
        double offsetX = dx / distance * pairSpacing / 2;
        double offsetZ = dz / distance * pairSpacing / 2;
        int version = pairVersion;
        Action failed = () =>
        {
            if (pairVersion != version || partner != other || playing) return;
            // Reaching the partner's collision boundary can report a stuck path.
            // Let the next tick start the pose when already inside arrival range.
            Face(other);
            other.Face(this);
            if (!InReach(other) || !other.InReach(this) || !HasDirectContact(other)) EndPair();
        };
        entity.StartAnimation("walk");
        other.entity.StartAnimation("walk");
        taskAi.PathTraverser.NavigateTo_Async(new Vec3d(midX - offsetX, entity.Pos.Y, midZ - offsetZ),
            moveSpeed, ArrivalTolerance, () => { }, failed);
        if (partner == null) return;
        other.taskAi.PathTraverser.NavigateTo_Async(new Vec3d(midX + offsetX, other.entity.Pos.Y, midZ + offsetZ),
            moveSpeed, ArrivalTolerance, () => { }, failed);
    }

    void Face(FSWildsInteractions other)
    {
        // The bison shape faces the opposite way from Vec3d.Ahead's forward axis.
        entity.Pos.Yaw = FswInteractionReach.FacingYaw(entity.Pos.XYZ, other.entity.Pos.XYZ) + (float)Math.PI;
    }

    bool InReach(FSWildsInteractions other) => FswInteractionReach.WithinReach(
        entity.SelectionBox, entity.Pos.XYZ, FswInteractionReach.FacingYaw(entity.Pos.XYZ, other.entity.Pos.XYZ),
        other.entity.SelectionBox, other.entity.Pos.XYZ, minDist, minVerDist);

    bool HasDirectContact(FSWildsInteractions other)
    {
        // Vanilla tries the sight line at three heights before rejecting contact.
        Vec3d from = entity.Pos.XYZ.Add(0, 1.0 / 32, 0);
        Vec3d to = other.entity.Pos.XYZ.Add(0, 1.0 / 32, 0);
        for (int i = 0; i < 3; i++)
        {
            BlockSelection block = null;
            EntitySelection selected = null;
            entity.World.RayTraceForSelection(from, to, ref block, ref selected, null, candidate => false);
            if (block == null) return true;
            from.Y += entity.SelectionBox.Y2 * 7.0 / 16;
            to.Y += other.entity.SelectionBox.Y2 * 7.0 / 16;
        }
        return false;
    }

    void Halt()
    {
        taskAi?.PathTraverser.Stop();
        if (entity is EntityAgent agent) agent.ServerControls.StopAllMovement();
        entity.StopAnimation("walk");
        entity.StopAnimation("run");
    }

    void ScheduleNext() => nextSearch = entity.World.ElapsedMilliseconds + 2500 + entity.World.Rand.Next(42501);

    void EndPair()
    {
        var other = partner;
        if (other == null) return;
        partner = null;
        other.partner = null;
        playing = other.playing = false;
        leader = other.leader = false;
        Halt();
        other.Halt();
        entity.StopAnimation(animation);
        other.entity.StopAnimation(other.animation);
        ScheduleNext();
        other.ScheduleNext();
    }

    public override void OnEntityReceiveDamage(DamageSource source, ref float damage)
    {
        if (damage > 0 && source?.Type != EnumDamageType.Heal) EndPair();
        base.OnEntityReceiveDamage(source, ref damage);
    }

    public override void OnEntityDespawn(EntityDespawnData despawn)
    {
        EndPair();
        if (taskAi != null)
        {
            taskAi.TaskManager.OnShouldExecuteTask -= AllowTask;
            taskAi.TaskManager.OnExecuteTask -= BeforeTaskStarts;
        }
        base.OnEntityDespawn(despawn);
    }
}
