using System;
using Vintagestory.API.MathTools;

namespace FeverstoneWilds;

public static class FswInteractionReach
{
    // Vec3d.Ahead advances along negative sin(yaw), negative cos(yaw).
    public static float FacingYaw(Vec3d from, Vec3d to) =>
        (float)Math.Atan2(from.X - to.X, from.Z - to.Z);

    // Same front-point -> target selection-box geometry as
    // vanilla AiTaskBaseTargetable.hasDirectContact (including vertical tolerance).
    public static bool WithinReach(Cuboidf ownBox, Vec3d ownPosition, float yaw,
        Cuboidf targetBox, Vec3d targetPosition, float minDist, float minVerDist)
    {
        var box = targetBox.ToDouble().Translate(targetPosition.X, targetPosition.Y, targetPosition.Z);
        var front = ownPosition.Clone().Add(0, ownBox.Y2 / 2, 0).Ahead(ownBox.XSize / 2, 0f, yaw);
        return box.ShortestDistanceFrom(front) < minDist
            && Math.Abs(box.ShortestVerticalDistanceFrom(front.Y)) < minVerDist;
    }
}
