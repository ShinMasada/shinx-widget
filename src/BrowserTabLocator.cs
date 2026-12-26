using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace ShinxWidget
{
    internal struct BrowserTabLocation
    {
        internal Point? Point;
        internal bool HasCloseButton;
    }

    internal sealed class BrowserTabLocator
    {
        private BrowserTab requested, pendingTab;
        private Task<BrowserTabLocation> pending;
        private BrowserTabLocation last;
        private double requestedAt, checkedAt;
        private bool ready;

        internal bool TryLocate(BrowserTab tab, double now, out BrowserTabLocation location)
        {
            if (!tab.IsSame(requested))
            {
                requested = tab;
                requestedAt = now;
                last = default(BrowserTabLocation);
                ready = false;
            }
            if (pending != null && pending.IsCompleted)
            {
                if (tab.IsSame(pendingTab))
                {
                    last = pending.Result;
                    checkedAt = now;
                    ready = true;
                }
                pending = null;
            }
            if (pending == null && (!ready || now - checkedAt >= 0.3))
            {
                pendingTab = tab;
                pending = Task.Run(() => Locate(tab.Foreground.Handle));
            }
            location = last;
            return ready || now - requestedAt >= 0.8;
        }

        internal static BrowserTabLocation Locate(IntPtr handle)
        {
            WindowsApi.Rectangle window;
            if (!WindowsApi.TryBounds(handle, out window)) return default(BrowserTabLocation);
            var bounds = new Rect(window.Left, window.Top, window.Width, window.Height);
            try
            {
                var cache = new CacheRequest();
                cache.Add(AutomationElement.ControlTypeProperty);
                cache.Add(AutomationElement.ClassNameProperty);
                cache.Add(AutomationElement.AutomationIdProperty);
                cache.Add(AutomationElement.NameProperty);
                cache.Add(AutomationElement.IsOffscreenProperty);
                cache.Add(AutomationElement.BoundingRectangleProperty);
                cache.Add(SelectionItemPattern.IsSelectedProperty);
                using (cache.Activate())
                {
                    var root = AutomationElement.FromHandle(handle);
                    var tab = FindSelectedTab(root, cache, bounds);
                    if (tab == null) return default(BrowserTabLocation);
                    var tabBounds = VisibleBounds(tab, bounds);
                    var close = FindCloseButton(tab, cache, tabBounds);
                    if (close.HasValue) return new BrowserTabLocation { Point = close, HasCloseButton = true };
                    return new BrowserTabLocation { Point = Center(tabBounds) };
                }
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return default(BrowserTabLocation);
        }

        private static AutomationElement FindSelectedTab(AutomationElement root, CacheRequest cache, Rect window)
        {
            if (root == null) return null;
            var pending = new Queue<AutomationElement>();
            pending.Enqueue(root);
            var walker = TreeWalker.RawViewWalker;
            const int scanLimit = 420;
            for (int i = 0; pending.Count > 0 && i < scanLimit; i++)
            {
                var item = pending.Dequeue();
                var type = item.Cached.ControlType;
                if (type == ControlType.TabItem)
                {
                    if (Equals(item.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true), true) &&
                        !VisibleBounds(item, window).IsEmpty) return item;
                }
                // The strip is browser chrome. Stay out of the page and pop-up menus.
                else if (type == ControlType.Window || type == ControlType.Pane || type == ControlType.Group ||
                    type == ControlType.Tab || type == ControlType.ToolBar || type == ControlType.Custom)
                {
                    for (var child = walker.GetFirstChild(item, cache); child != null && pending.Count < scanLimit;
                        child = walker.GetNextSibling(child, cache))
                        pending.Enqueue(child);
                }
            }
            return null;
        }

        private static Point? FindCloseButton(AutomationElement tab, CacheRequest cache, Rect tabBounds)
        {
            var walker = TreeWalker.RawViewWalker;
            for (var child = walker.GetFirstChild(tab, cache); child != null; child = walker.GetNextSibling(child, cache))
            {
                var info = child.Cached;
                if (info.ControlType != ControlType.Button) continue;
                if (info.ClassName.IndexOf("TabCloseButton", StringComparison.OrdinalIgnoreCase) < 0 &&
                    !String.Equals(info.AutomationId, "CloseTabButton", StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(info.Name, "Close tab", StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(info.Name, "Close", StringComparison.OrdinalIgnoreCase)) continue;
                Rect close = VisibleBounds(child, tabBounds);
                if (!close.IsEmpty) return Center(close);
            }
            return null;
        }

        private static Rect VisibleBounds(AutomationElement element, Rect clip)
        {
            var info = element.Cached;
            Rect rect = info.BoundingRectangle;
            if (info.IsOffscreen || rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) return Rect.Empty;
            rect.Intersect(clip);
            return rect.Width > 0 && rect.Height > 0 ? rect : Rect.Empty;
        }

        private static Point Center(Rect bounds)
        {
            return new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        }
    }
}
