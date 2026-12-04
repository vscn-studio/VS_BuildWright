using System.Numerics;
using ImGuiNET;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Buildwright.Client;

internal sealed class BlueprintEditorInventory(ICoreClientAPI api) : IDisposable
{
    private sealed class Entry(CollectibleObject collectible, ItemStack? variant = null)
    {
        public readonly CollectibleObject Collectible = collectible;
        public readonly string Code = collectible.Code.ToString();
        private ItemStack? stack = variant;
        public ItemStack Stack => stack ??= new(Collectible);
        private string? name;
        public string Name
        {
            get
            {
                if (name != null) return name;
                try { name = Stack.GetName() ?? Code; }
                catch { name = Code; }
                return name;
            }
        }
    }
    private Entry[]? catalog;
    private Entry[] results = [];
    private readonly Dictionary<Entry, int> thumbnails = [];
    private string search = "";
    private int filter, page;
    private bool disposed;
    private static string L(string key) => BuildwrightLang.Get("ui.editor." + key);

    private IEnumerable<Entry> Entries(CollectibleObject collectible)
    {
        if (collectible is BlockShapeFromAttributes || collectible is Item && collectible.CreativeInventoryStacks?.Length > 0)
        {
            List<ItemStack>? variants;
            try { variants = collectible.GetHandBookStacks(api); }
            catch { variants = null; }
            if (variants is { Count: > 0 })
            {
                foreach (var stack in variants)
                    if (stack.Collectible?.Code != null) yield return new(stack.Collectible,stack);
                yield break;
            }
        }
        yield return new(collectible);
    }

    internal ItemStack? Dragged { get; private set; }
    internal void Draw(string selectedCode, ItemStack? selected, Action<ItemStack> select)
    {
        var changed = false;
        if (catalog == null)
        {
            catalog = (api.World.Collectibles ?? []).Where(c => c?.Code != null && c.Id > 0)
                .SelectMany(Entries).OrderBy(e => e.Code, StringComparer.OrdinalIgnoreCase).ToArray();
            changed = true;
        }
        ImGui.SetNextItemWidth(-1);
        changed |= ImGui.InputTextWithHint("##find", L("search"), ref search, 256);
        ImGui.SetNextItemWidth(-1);
        string[] filters = [L("all"), L("blocks"), L("items")];
        changed |= ImGui.Combo("##filter", ref filter, filters, filters.Length);
        if (changed)
        {
            string query = search.Trim();
            results = catalog.Where(e => (filter == 0 || (filter == 1) == (e.Collectible is Block)) &&
                (e.Code.Contains(query, StringComparison.OrdinalIgnoreCase) || e.Name.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
            page = 0;
        }
        const float icon = 38;
        int columns = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + ImGui.GetStyle().ItemSpacing.X) /
            (icon + ImGui.GetStyle().ItemSpacing.X)));
        int pageSize = columns * Math.Clamp((int)((ImGui.GetContentRegionAvail().Y - 38) / (icon + ImGui.GetStyle().ItemSpacing.Y)), 2, 10);
        int pages = Math.Max(1, (results.Length + pageSize - 1) / pageSize);
        page = Math.Clamp(page, 0, pages - 1);
        if (ImGui.ArrowButton("##previous", ImGuiDir.Left) && page > 0) page--;
        ImGui.SameLine();
        if (ImGui.ArrowButton("##next", ImGuiDir.Right) && page + 1 < pages) page++;
        ImGui.SameLine();
        ImGui.TextUnformatted($"{page + 1} / {pages}  ({results.Length})");
        var visible = results.Skip(page * pageSize).Take(pageSize).ToArray();
        // Atlas slots from previous pages are no longer referenced by this frame.
        foreach (var old in thumbnails.Keys.Except(visible).ToArray()) Release(old);
        for (int i = 0; i < visible.Length; i++)
        {
            var entry = visible[i];
            if (i % columns != 0) ImGui.SameLine();
            ImGui.PushID(i);
            var start = ImGui.GetCursorScreenPos();
            if (ImGui.Button("##slot", new(icon))) select(entry.Stack);
            if (ImGui.BeginDragDropSource())
            {
                Dragged = entry.Stack;
                ImGui.SetDragDropPayload("BUILDWRIGHT_COLLECTIBLE", IntPtr.Zero, 0);
                ImGui.TextUnformatted(entry.Name);
                ImGui.EndDragDropSource();
            }
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(entry.Name + "\n" + entry.Code);
            if (!thumbnails.TryGetValue(entry, out int subId))
            {
                thumbnails[entry] = -1;
                if (api.Render != null && api.ItemTextureAtlas is { } atlas)
                {
                    try
                    {
                        api.Render.RenderItemStackToAtlas(entry.Stack, atlas, 32, id =>
                        {
                            if (disposed || !thumbnails.TryGetValue(entry, out int state) || state != -1)
                            { if (id >= 0) atlas.FreeTextureSpace(id); }
                            else thumbnails[entry] = id;
                        });
                    }
                    catch { thumbnails[entry] = -2; }
                }
                subId = thumbnails[entry];
            }
            var draw = ImGui.GetWindowDrawList();
            if (subId >= 0 && api.ItemTextureAtlas.Positions[subId] is { } pos)
                draw.AddImage((nint)pos.atlasTextureId, start + new Vector2(3), start + new Vector2(icon - 3),
                    new(pos.x1, pos.y2), new(pos.x2, pos.y1));
            else
            {
                var label = entry.Collectible.Code.Path;
                draw.AddText(start + new Vector2(4, 10), 0xffeeeeee, label.AsSpan(0, Math.Min(3, label.Length)));
            }
            if (entry.Code == selectedCode && (selected == null || entry.Stack == selected))
                draw.AddRect(start, start + new Vector2(icon), 0xff87d9fa, 2, ImDrawFlags.None, 2);
            ImGui.PopID();
        }
    }

    private void Release(Entry entry)
    {
        if (thumbnails.Remove(entry, out int id) && id >= 0) api.ItemTextureAtlas.FreeTextureSpace(id);
    }
    public void Dispose()
    {
        disposed = true;
        foreach (var entry in thumbnails.Keys.ToArray()) Release(entry);
    }
}
