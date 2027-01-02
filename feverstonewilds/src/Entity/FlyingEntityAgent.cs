using FeverstoneWilds.Flight.Behavior;
using Vintagestory.API.Common;

namespace FeverstoneWilds.Flight;

public class FlyingEntityAgent : EntityAgent
{
    // Ground-step pitch depends on the sign of the elevation change. In flight
    // the mounted pose already supplies the angle, including across the horizon.
    public override bool CanStepPitch => base.CanStepPitch && GetBehavior<BehaviorFlight>()?.IsFlying != true;

    public override bool ApplyGravity
    {
        get
        {
            BehaviorFlight flight = GetBehavior<BehaviorFlight>();
            return flight == null || !flight.IsFlying;
        }
    }
}
