using CS2Chaos.Binds;

namespace CS2Chaos.Effects;

/// <summary>Shared plumbing for the input effects: metadata, bind-availability checks, key blocks and human-like taps.</summary>
public abstract class InputEffectBase : IEffect
{
    protected InputEffectBase(string id, string name, EffectCategory category, double seconds)
    {
        Id = id;
        Name = name;
        Category = category;
        DefaultDuration = TimeSpan.FromSeconds(seconds);
    }

    public string Id { get; }
    public string Name { get; }
    public EffectCategory Category { get; }
    public TimeSpan DefaultDuration { get; }

    /// <summary>Actions of which at least one must be bound for the effect to run (empty = no bind needed).</summary>
    protected abstract IReadOnlyList<string> RequiredActions { get; }

    public virtual string? WhyUnavailable(EffectContext ctx)
    {
        if (RequiredActions.Count == 0) return null;
        var binds = ctx.Binds();
        foreach (var a in RequiredActions)
            if (binds.IsBound(a)) return null;
        return $"{RequiredActions[0]} is not bound";
    }

    public virtual void Start(EffectContext ctx) { }
    public virtual void Tick(EffectContext ctx, TimeSpan dt) { }
    public virtual void Stop(EffectContext ctx) { }

    protected static void HumanTap(EffectContext ctx, InputKey key) =>
        ctx.Injector.Tap(key, ctx.Rng.Next(40, 91));

    protected static double RandomBetween(EffectContext ctx, double min, double max) =>
        min + ctx.Rng.NextDouble() * (max - min);

    /// <summary>
    /// "+x" actions of the keys' current (journal-aware original) binds, distinct, in key order. Read them BEFORE the
    /// keys are rebound, then call <see cref="ReleaseHoldActions"/> right after the <c>SetBinds</c>.
    /// </summary>
    protected static IReadOnlyList<string> HoldActionsOf(EffectContext ctx, IEnumerable<string> keyNames) =>
        keyNames.SelectMany(k => BindKeys.ActionsOf(ctx.Console.OriginalBind(k)))
            .Where(a => a.Length > 1 && a[0] == '+')
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// CS2 runs the "-" form of a key's bind at release time: a key rebound or unbound while held would leave its old
    /// "+x" held forever. Journals a release <c>Apply(Id, "-x", "-x")</c> per action, so it is sent right after the
    /// rebind and again by the restore (after the binds are put back; held keys are then re-pressed).
    /// </summary>
    protected void ReleaseHoldActions(EffectContext ctx, IReadOnlyList<string> holdActions)
    {
        foreach (var a in holdActions)
        {
            var release = "-" + a[1..];
            ctx.Console.Apply(Id, release, release);
        }
    }

    /// <summary>Filter-blocks keyboard keys for this effect (owner = this); keys the user is holding get an injected Up.</summary>
    protected void BlockKeyboardKeys(EffectContext ctx, IEnumerable<InputKey> keys)
    {
        // Ups enqueued under the filter lock: atomic against a concurrent HeldKeyRepress re-press.
        ctx.Filter.AddBlock(this, keys.Where(k => k.Kind == InputKind.Key), ctx.Injector);
    }

    /// <summary>Removes this effect's blocks; keys still held are re-pressed untracked, only while CS2 is focused.</summary>
    protected void UnblockKeys(EffectContext ctx)
    {
        // Out of focus the Down would land in another window; the user re-presses the key on return.
        // Focus is checked before taking the filter lock (it is an external call).
        bool focused;
        try { focused = ctx.InputTargetFocused(); }
        catch (Exception) { focused = false; }
        // Keys the user still holds are restored untracked (so a ReleaseAll right after this does not Up them),
        // enqueued under the filter lock so a block added concurrently by another effect can't be undone.
        ctx.Filter.RemoveBlocks(this, focused ? ctx.Injector : null);
    }
}

/// <summary>
/// Blocks every key bound to a set of actions for the duration. Keyboard keys: filter block. Mouse buttons and
/// wheel (which the hooks can't stop): unbound through the console, <c>SetBinds(Id, key → null)</c>, restored on Stop.
/// Without a ready console only keyboard keys are blocked; unavailable only when nothing is blockable.
/// Keys that also carry chat/console are never touched.
/// </summary>
public class BlockEffect : InputEffectBase
{
    private readonly string[] _actions;

    public BlockEffect(string id, string name, double seconds, params string[] actions)
        : base(id, name, EffectCategory.Block, seconds) => _actions = actions;

    protected override IReadOnlyList<string> RequiredActions => _actions;

    /// <summary>Actions whose keys get blocked at Start; overridden by effects that pick a subset.</summary>
    protected virtual IReadOnlyList<string> ActionsToBlock(EffectContext ctx) => _actions;

    public override string? WhyUnavailable(EffectContext ctx)
    {
        if (BindKeys.KeyboardKeysFor(ctx.Binds(), _actions).Count > 0) return null;
        bool mouse = BindKeys.MouseKeysFor(ctx.Console, _actions).Count > 0;
        if (mouse) return ctx.Console.Ready ? null : ctx.Console.UnavailableReason ?? ConsoleEffectBase.NotReadyReason;
        return base.WhyUnavailable(ctx) ?? "only chat/console keys are bound";
    }

    public override void Start(EffectContext ctx)
    {
        var actions = ActionsToBlock(ctx);
        BlockKeyboardKeys(ctx, BindKeys.KeyboardKeysFor(ctx.Binds(), actions));
        if (!ctx.Console.Ready) return;
        var mouse = BindKeys.MouseKeysFor(ctx.Console, actions);
        if (mouse.Count > 0)
        {
            var held = HoldActionsOf(ctx, mouse);
            ctx.Console.SetBinds(Id, mouse.ToDictionary(k => k, _ => (string?)null, StringComparer.OrdinalIgnoreCase));
            ReleaseHoldActions(ctx, held); // unbinding MOUSE1 mid-spray must not leave +attack held
        }
    }

    public override void Stop(EffectContext ctx)
    {
        ctx.Console.Restore(Id);
        UnblockKeys(ctx);
    }
}

/// <summary>Blocks the keys of one random movement action, chosen at the first Start of an activation.</summary>
public sealed class BrokenKeyEffect : BlockEffect, IPerActivation
{
    private static readonly string[] Movement = { "+forward", "+back", "+left", "+right" };
    private string? _chosen;

    public BrokenKeyEffect() : base("broken_key", "Broken Key", 20, Movement) { }

    public void ResetActivation() => _chosen = null;

    protected override IReadOnlyList<string> ActionsToBlock(EffectContext ctx)
    {
        var binds = ctx.Binds();
        if (_chosen is null || !binds.IsBound(_chosen))
        {
            var bound = Movement.Where(binds.IsBound).ToList();
            if (bound.Count == 0) return Array.Empty<string>();
            _chosen = bound[ctx.Rng.Next(bound.Count)];
        }
        return new[] { _chosen };
    }
}
