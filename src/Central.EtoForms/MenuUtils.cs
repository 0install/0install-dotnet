// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

namespace ZeroInstall.Central.EtoForms;

/// <summary>
/// Helpers for menus opened by buttons.
/// </summary>
internal static class MenuUtils
{
    /// <summary>
    /// Creates a menu item that runs an <paramref name="action"/> when clicked.
    /// </summary>
    public static ButtonMenuItem MenuItem([Localizable(true)] string text, Action action)
    {
        var item = new ButtonMenuItem {Text = text};
        item.Click += delegate { action(); };
        return item;
    }

    /// <summary>
    /// Adds groups of menu items to a menu, with separators between non-empty groups.
    /// </summary>
    /// <remarks>Leave out unavailable items rather than hiding them, so that menus do not end up with stray separators.</remarks>
    public static void AddGroups(MenuItemCollection items, params IEnumerable<MenuItem>[] groups)
    {
        foreach (var group in groups.Select(x => x.ToList()).Where(x => x.Count != 0))
        {
            if (items.Count != 0) items.Add(new SeparatorMenuItem());
            foreach (var item in group) items.Add(item);
        }
    }
}
