using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Reactivity;
using HultUI.Core.Threading;

namespace HultUI.Core.Components;

/// <summary>
/// An element that hosts a Component, wrapping its Build() in a reactive Effect.
/// On first build, the built tree becomes the host's single child.
/// On subsequent rebuilds, the new tree is diffed against the existing child.
/// </summary>
public sealed class ComponentHost : Element
{
    private static long s_nextKey;
    private readonly Component _component;
    private Effect? _buildEffect;

    /// <summary>
    /// The component this host builds. Exposed so tooling (the DevTools inspector)
    /// can label a node with the component the app author wrote rather than the
    /// generic host element.
    /// </summary>
    public Component Component => _component;

    public ComponentHost(Component component)
    {
        _component = component;
        _component.Host = this;

        // Key by component identity, so a keyed reconcile matches a host only to itself. A
        // counter, not RuntimeHelpers.GetHashCode: hash codes repeat. The reconciler checks the
        // component as well (TreeDiffer.CanPatch), since an app can overwrite this key.
        Key = $"\0CH:{Interlocked.Increment(ref s_nextKey)}";

        // Eagerly run first build so the element tree is ready
        // before the host is necessarily mounted in a parent.
        try
        {
            _buildEffect = new Effect(Rebuild);
        }
        finally
        {
            // It threw, to whoever asked for the host: the next Mount() makes another.
            if (_buildEffect is null) _component.Host = null;
        }
    }

    private void Rebuild()
    {
        // One try for both ends: each costs a component that builds little a tenth of its build.
        var making = Making.Now;
        int mark = making.Push(this);
        long build = 0;
        try
        {
            _component.OnBeforeBuild();
            // A persistent child component the build hands on is moved into the new tree without
            // marking where it was; the reconcile below puts it back unmarked when it lands in the
            // same place, and marks the old parent when it does not (Element.DetachSilently).
            build = Element.BeginBuild();
            var newTree = _component.Build();
            Element.EndBuild(build, built: true);
            build = 0;

            if (Children.Count == 0)
            {
                AddChild(newTree);
                if (!TreeDiffer.IsReconciling && Element.Building == 0) Element.FlushPendingMoves();
            }
            else
            {
                TreeDiffer.Reconcile(this, Children[0], newTree);
            }

            _component.OnAfterBuild();
        }
        finally
        {
            if (build != 0)
            {
                // Build() threw, and the tree it was making is lost: the child components it had
                // already moved there go back, or they are off the screen until a build succeeds.
                Element.EndBuild(build, built: false);
                making.Lose(mark);
            }
            making.Pop();
        }
    }

    /// <summary>
    /// Forces a full rebuild of this component, bypassing dependency checks.
    /// Used by hot reload to pick up code changes.
    /// </summary>
    internal void ForceRebuild()
    {
        // Component.MarkDirty() and hot reload reach the tree here without passing
        // through a Signal write, so the reactive guard would not see them.
        UIThread.VerifyAccess("Component.MarkDirty");

        if (_buildEffect is null) return;
        // A rebuild requested while a reconcile is in progress (e.g. MarkDirty from a
        // BlurEvent handler fired as the focused element is removed) must not run a
        // nested reconcile — it would mutate the child collection the outer pass is
        // enumerating. Defer it until the outermost reconcile unwinds.
        if (TreeDiffer.IsReconciling)
        {
            TreeDiffer.DeferRebuild(this);
            return;
        }
        // Run THROUGH the effect (forced past its change check) so Build()'s reactive
        // reads are re-tracked. Calling Rebuild() directly left the effect subscribed
        // only to whatever an earlier build happened to read, so any source first read
        // during a MarkDirty rebuild — e.g. a freshly created per-key AsyncLoader —
        // was never subscribed to, and its later completion went unobserved.
        _buildEffect.Execute(force: true);
        // The effect has finished executing, so any rebuild deferred during a reconcile
        // it ran can now execute without hitting the effect's re-entrancy guard.
        TreeDiffer.DrainDeferred();
    }

    /// <summary>Runs a rebuild that was deferred because it was requested mid-reconcile.</summary>
    internal override void RunDeferredRebuild() => _buildEffect?.Execute(force: true);

    /// <summary>What it was made for is not going to be shown (<see cref="Making.Lose"/>).</summary>
    internal void Discard()
    {
        if (_buildEffect is null || IsHosted) return;
        if (IsMounted)
        {
            Unmount();
            return;
        }
        _buildEffect.Dispose();
        _buildEffect = null;
        _component.Host = null;
    }

    protected override void OnMounted()
    {
        if (_buildEffect == null)
        {
            _component.Host = this;
            _buildEffect = new Effect(Rebuild);
        }
        try
        {
            _component.OnMount();
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e, this, UnhandledExceptionSource.Mount))
        {
            // Half mounted, it is not shown as if it worked: an empty box that builds no more, until
            // it is taken out of the tree and put in again, which makes the effect anew above.
            _buildEffect?.Dispose();
            _buildEffect = null;
            while (Children.Count > 0) RemoveChild(Children[^1]);
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.Mount, this)) throw;
        }
    }

    protected override void OnUnmounted()
    {
        _buildEffect?.Dispose();
        _buildEffect = null;
        try
        {
            _component.OnUnmount();
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e, this, UnhandledExceptionSource.Mount))
        {
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.Mount, this)) throw;
        }
        _component.Host = null;
    }

    /// <summary>It draws nothing: what it holds does.</summary>
    internal override bool FillsBox => false;

    internal override void PatchFrom(Element source)
    {
        // ComponentHost identity is tied to its component instance.
        // It should not be patched — only replaced if the component type differs.
        base.PatchFrom(source);
    }
}
