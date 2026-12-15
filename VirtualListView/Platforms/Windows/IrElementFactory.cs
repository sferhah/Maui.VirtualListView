using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.Maui;

internal class IrElementFactory : IElementFactory, IDisposable
{
	readonly IMauiContext context;
	readonly PositionalViewSelector selector;
	readonly VirtualListViewHandler handler;
	readonly HashSet<IrElementContainer> active = new();
	// More spare rows than the pool's defaults (2 per template, twice the visible rows): lists with many templates,
	// such as forms, then reuse rows when scrolling fast instead of building new ones (measured: about 20% less time per row).
	readonly ReusableViewPool<IrElementContainer> pool = new(container => container.ContentOwner.Release(),
		perKey: 8, minimumCapacity: 16, activeFactor: 4);
	bool disposed;

	public IrElementFactory(IMauiContext context, PositionalViewSelector selector, VirtualListViewHandler handler)
	{
		this.context = context;
		this.selector = selector;
		this.handler = handler;
	}

	internal IEnumerable<IrElementContainer> ActiveElements => active;

	public UIElement GetElement(ElementFactoryGetArgs args)
	{
		ObjectDisposedException.ThrowIf(disposed, this);
		if (args.Data is not IrDataWrapper wrapper || wrapper.position is not PositionInfo info)
			throw new InvalidOperationException("The ItemsRepeater requested an invalid VirtualListView row.");

		var reuseId = selector.ViewSelector.GetReuseId(info, wrapper.data);
		var container = pool.Take(reuseId) ?? new IrElementContainer(context, reuseId, selector, handler);
		active.Add(container);
		container.UpdateOrientation();
		info.IsSelected = info.Kind == PositionKind.Item && handler.IsItemSelected(info.SectionIndex, info.ItemIndex);
		container.IsRecycled = false;
		try { handler.BindRetained(container.ContentOwner, info, wrapper.data, wrapper.key); }
		catch
		{
			active.Remove(container);
			container.ContentOwner.Release();
			throw;
		}
		container.UpdateAccessibility();
		return container;
	}

	public void RecycleElement(ElementFactoryRecycleArgs args)
	{
		if (args.Element is not IrElementContainer container || !active.Remove(container))
			return;
		container.IsRecycled = true;
		container.ContentOwner.Unbind();
		container.UpdateAccessibility();
		if (disposed)
			container.ContentOwner.Release();
		else
			pool.Return(container.ReuseId, container, active.Count);
	}

	public void ResetTemplates() => pool.Clear();
	internal void Rebind(KeyedUpdatePlan plan)
	{
		foreach (var container in active.ToArray())
		{
			handler.RebindRetained(container.ContentOwner, plan);
			container.UpdateAccessibility();
		}
	}

	internal void UpdateAccessibility()
	{
		foreach (var container in active)
			container.UpdateAccessibility();
	}

	public void Dispose()
	{
		if (disposed)
			return;
		disposed = true;
		var containers = active.ToArray();
		active.Clear();
		foreach (var container in containers)
		{
			container.IsRecycled = true;
			container.ContentOwner.Release();
		}
		pool.Dispose();
	}
}
