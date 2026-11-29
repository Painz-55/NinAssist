using NinOnlineAutoAssist.Core;
using NinOnlineAutoAssist.Core.Abstractions;
using NinOnlineAutoAssist.Core.Config;

namespace NinOnlineAutoAssist.Live;

public enum CombatAction { Attack, Tool }

public static class CombatDispatchFreshness
{
    // A projectile/frontal attack must use a post-read, near-immediate orientation sample.
    // Slow map-census frames may still update the UI, but cannot authorize this key.
    public static bool Allows(LiveFrame? frame, long nowMs, int maximumAgeMs = 80) =>
        frame is not null && nowMs >= frame.CapturedAtMs &&
        nowMs - frame.CapturedAtMs <= maximumAgeMs &&
        frame.ReadDurationMs is >= 0 && frame.ReadDurationMs <= maximumAgeMs;
}

/// <summary>Geometric attempt filter, NOT a claim about the server's exact hitbox or projectile collision.</summary>
public static class CombatGeometry
{
    public static Direction AttackDirection(LiveFrame frame, CombatAssistSettings settings)
    {
        if (settings.AttackMode == AutoAttackMode.Melee ||
            frame.Snapshot.Target is not { IsAlive: true, IsTargeted: true } target || !frame.Snapshot.Player.IsAlive)
            return Direction.None;
        var facing = frame.Snapshot.Player.Facing;
        // With a wide Fan corridor the current facing might already pass the range filter while
        // pointing across the target. Prefer the target's dominant axis before each Fan attempt.
        if (settings.AttackMode != AutoAttackMode.Fan && InRange(frame, CombatAction.Attack, settings)) return facing;
        var dx = target.PositionX - frame.Snapshot.Player.PositionX;
        var dy = target.PositionY - frame.Snapshot.Player.PositionY;
        if (!double.IsFinite(dx) || !double.IsFinite(dy)) return Direction.None;
        // A narrow frontal weapon cannot hit a diagonal target merely by turning.
        var directions = Math.Abs(dx) >= Math.Abs(dy)
            ? new[] { dx > 0 ? Direction.Right : Direction.Left, dy > 0 ? Direction.Down : Direction.Up }
            : new[] { dy > 0 ? Direction.Down : Direction.Up, dx > 0 ? Direction.Right : Direction.Left };
        foreach (var direction in directions)
            if (InRange(frame with { Snapshot = frame.Snapshot with
                { Player = frame.Snapshot.Player with { Facing = direction } } }, CombatAction.Attack, settings))
                return direction;
        return Direction.None;
    }

    public static bool InRange(LiveFrame frame, CombatAction action, CombatAssistSettings settings)
    {
        if (action is not (CombatAction.Attack or CombatAction.Tool)) return false;
        if (frame.Snapshot.Target is not { IsAlive: true, IsTargeted: true } target || !frame.Snapshot.Player.IsAlive) return false;
        var player = frame.Snapshot.Player;
        var dx = target.PositionX - player.PositionX;
        var dy = target.PositionY - player.PositionY;
        if (!double.IsFinite(dx) || !double.IsFinite(dy)) return false;
        if (action == CombatAction.Attack && settings.AttackMode == AutoAttackMode.Melee)
            return dx * dx + dy * dy <= settings.WeaponRadius * settings.WeaponRadius;
        // Fan keeps the straight facing filter, with AA's configurable range and its own width.
        var (range, width) = action == CombatAction.Tool
            ? (settings.ToolRange, settings.ToolHalfWidth) : settings.AttackMode switch
        {
            AutoAttackMode.Fan => (settings.WeaponRadius, settings.EffectiveFanHalfWidth),
            _ => (double.NaN, double.NaN)
        };
        var (forward, lateral) = player.Facing switch
        {
            Direction.Up => (-dy, Math.Abs(dx)), Direction.Down => (dy, Math.Abs(dx)),
            Direction.Left => (-dx, Math.Abs(dy)), Direction.Right => (dx, Math.Abs(dy)),
            _ => (double.NaN, double.NaN)
        };
        return forward > 0 && forward <= range && lateral <= width;
    }

    public static string DescribeAttack(CombatAssistSettings settings) => settings.AttackMode switch
    {
        AutoAttackMode.Melee => $"Melee radial <= {settings.WeaponRadius} tiles",
        AutoAttackMode.Fan => $"Fan reto <= {settings.WeaponRadius}, meia-largura {settings.EffectiveFanHalfWidth} tiles (tecla AA)",
        _ => "AA inválido/bloqueado"
    };
}

public sealed class AutoAttackToolEngine
{
    private readonly IMonotonicClock _clock;
    private readonly Func<CombatAction, string, ActionResult> _execute;
    private readonly Func<LiveFrame, Direction, ActionResult>? _prepareAttack;
    private readonly CombatAssistSettings _settings;
    private long? _lastAttack, _lastTool;
    public string Status { get; private set; } = "AA/Tool OFF";

    public AutoAttackToolEngine(IMonotonicClock clock, CombatAssistSettings settings,
        Func<CombatAction, string, ActionResult> execute, Func<LiveFrame, Direction, ActionResult>? prepareAttack = null)
    { settings.Validate(); _clock = clock; _settings = settings; _execute = execute; _prepareAttack = prepareAttack; }

    public void Reset() { _lastAttack = _lastTool = null; Status = "AA/Tool OFF"; }

    public void Update(LiveFrame? frame, bool allowed, bool higherPriorityBusy)
        => Update(frame, allowed, allowed, higherPriorityBusy);

    public void Update(LiveFrame? frame, bool attackAllowed, bool toolAllowed, bool higherPriorityBusy)
    {
        if ((!attackAllowed && !toolAllowed) || frame is null) { Status = "AA/Tool bloqueado/desligado"; return; }
        var now = _clock.NowMs;
        if (now < frame.CapturedAtMs || now - frame.CapturedAtMs > 500 || frame.ReadDurationMs is < 0 or > 500)
        { Status = "AA/Tool: dados antigos"; return; }
        if (higherPriorityBusy) { Status = "AA/Tool: aguardando SubPunish/giro"; return; }
        var frontalFresh = CombatDispatchFreshness.Allows(frame, now);
        var attackDirection = _settings.AttackMode == AutoAttackMode.Melee
            ? Direction.None : CombatGeometry.AttackDirection(frame, _settings);
        var attack = attackAllowed && _settings.UseAttack && (_lastAttack is null || now - _lastAttack >= _settings.AttackIntervalMs) &&
            (_settings.AttackMode == AutoAttackMode.Melee
                ? CombatGeometry.InRange(frame, CombatAction.Attack, _settings)
                : frontalFresh && attackDirection != Direction.None && _prepareAttack is not null);
        var tool = toolAllowed && _settings.UseTool && (_lastTool is null || now - _lastTool >= _settings.ToolIntervalMs) &&
            frontalFresh && CombatGeometry.InRange(frame, CombatAction.Tool, _settings);
        if (tool && !attack && attackAllowed && _settings.UseAttack && _settings.AttackMode == AutoAttackMode.Melee &&
            CombatGeometry.InRange(frame, CombatAction.Attack, _settings) && _lastAttack is long lastAttack &&
            _settings.AttackIntervalMs - (now - lastAttack) is > 0 and <= 100)
        { Status = "AA/Tool: Tool pronta; aguardando até 100 ms pelo próximo AA para parear"; return; }
        if (!attack && !tool) { Status = frontalFresh ? "AA/Tool: aguardando intervalo/alcance/alinhamento frontal"
            : "AA/Tool: aguardando leitura rápida de direção (sem gastar intervalo)"; return; }
        var selected = attack ? CombatAction.Attack : CombatAction.Tool;
        if (selected == CombatAction.Attack && _settings.AttackMode == AutoAttackMode.Fan)
        {
            var prepared = _prepareAttack!(frame, attackDirection);
            if (!prepared.Accepted) { Status = $"AA {_settings.AttackMode}: {prepared.Reason}"; return; }
        }
        // Timestamp every attempt, including refusal: never spin SendInput on a held/manual key or bind fault.
        if (selected == CombatAction.Attack) _lastAttack = now; else _lastTool = now;
        var result = _execute(selected, selected == CombatAction.Attack ? _settings.AttackKey : _settings.ToolKey);
        var label = selected == CombatAction.Attack ? $"AA {_settings.AttackMode}" : "Tool";
        Status = result.Accepted ? $"{label}: tecla enviada; efeito/acerto NÃO confirmado" : $"{label}: {result.Reason}";
        if (selected == CombatAction.Attack && result.Accepted && tool && CombatDispatchFreshness.Allows(frame, _clock.NowMs))
        {
            // The caller rechecks the independent Tool safety gate at dispatch.
            _lastTool = _clock.NowMs;
            var toolResult = _execute(CombatAction.Tool, _settings.ToolKey);
            Status += toolResult.Accepted ? " + Tool: tecla enviada na mesma janela; efeito/acerto NÃO confirmado"
                : " + Tool: " + toolResult.Reason;
        }
    }
}
