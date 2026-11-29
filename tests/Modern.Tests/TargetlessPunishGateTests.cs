using NinOnlineAutoAssist.Core.Models;
using NinOnlineAutoAssist.Live;

namespace Modern.Tests;

public class TargetlessPunishGateTests
{
    [Fact]
    public void ConsumedSubComboDoesNotRequireSelectedTargetButCombatStillDoes()
    {
        var frame = new LiveFrame(new GameSnapshot
        {
            Player = new PlayerState { Id = "local", IsAlive = true }, Target = null
        }, 1000, 190, "Raizen Kaen", null, false, null, 20);

        Assert.True(LiveSafetyGate.CheckPunish(frame, 1020, true, true, true, false, false, false).Allowed);
        Assert.False(LiveSafetyGate.CheckTargetedModule(frame, 1020, true, true, true, false, false).Allowed);
        Assert.False(LiveSafetyGate.CheckPunish(frame, 1020, true, true, false, false, false, false).Allowed);
        Assert.False(LiveSafetyGate.CheckPunish(frame, 1020, true, true, true, true, false, false).Allowed);
        Assert.False(LiveSafetyGate.CheckPunish(frame, 1600, true, true, true, false, false, false).Allowed);
    }
}
