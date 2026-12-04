using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using ZuluLib;

namespace ZuluMcp.Model;

sealed class HeatLayer
{
    static readonly string[] RequiredNames =
    {
        "Источник", "Узел", "Потребитель", "Задвижка", "Участки",
    };

    public Layer Layer { get; }
    public IReadOnlyDictionary<string, ObjectType> Types { get; }

    HeatLayer(Layer layer, Dictionary<string, ObjectType> types)
    {
        Layer = layer;
        Types = types;
    }

    public static JsonObject Status(Zulu.IZulu zulu, Action<string> log)
    {
        var map = zulu.ActiveMapDoc
            ?? throw new Mcp.ToolError("Нет активной карты.");

        log("слоёв: " + map.Layers.Count);
        foreach (var layer in Enumerate(map.Layers))
            log($"слой «{layer.UserName}» / «{layer.Name}», тип {layer.Type}");

        var heat = Require(map);
        Journal(heat, log);

        var types = new JsonArray();
        foreach (var name in RequiredNames)
        {
            types.Add(new JsonObject
            {
                ["name"] = name,
                ["id"] = heat.Types[name].Id,
            });
        }

        return new JsonObject
        {
            ["zuluVersion"] = zulu.Version,
            ["build"] = zulu.BuildNumber,
            ["map"] = map.Name,
            ["mapPath"] = map.PathName,
            ["layer"] = heat.Layer.Name,
            ["layerUserName"] = heat.Layer.UserName,
            ["types"] = types,
            ["objectCount"] = heat.Layer.Elements.Count,
            ["listening"] = Com.PluginHost.ListenUrl,
        };
    }

    public static void RejectIfRemote(Zulu.IZulu zulu)
    {
        var map = zulu.ActiveMapDoc
            ?? throw new Mcp.ToolError("Нет активной карты.");
        var heat = Require(map);
        if (heat.Layer.IsRemote())
            throw new Mcp.ToolError("серверный слой этой версией не редактируется");
    }

    public static HeatLayer Require(MapDoc map)
    {
        HeatLayer? matched = null;
        foreach (var layer in Enumerate(map.Layers))
        {
            if (!TryRead(layer, out var types))
                continue;
            if (matched != null)
                throw new Mcp.ToolError(
                    "На карте больше одного теплового слоя. Оставьте активным один.");
            matched = new HeatLayer(layer, types);
        }

        if (matched == null)
            throw new Mcp.ToolError("На активной карте нет теплового слоя. Ничего не изменено.");

        return matched;
    }

    static void Journal(HeatLayer heat, Action<string> log)
    {
        foreach (var name in RequiredNames)
        {
            var type = heat.Types[name];
            var modes = (IObjectModes)type.Modes;
            for (short i = 1; i <= modes.Count; i++)
            {
                var mode = modes[i];
                var byId = modes[mode.Id];
                var byName = modes[mode.Name];
                string same = byId.Id == mode.Id && byName.Id == mode.Id ? "совпал" : "разошёлся";
                log($"тип «{type.Name}» режим id={mode.Id} name=«{mode.Name}» Item(id)/Item(name) {same}");
            }
        }

        log(heat.Layer.IsRemote() ? "слой серверный" : "слой локальный");
    }

    static bool TryRead(Layer layer, out Dictionary<string, ObjectType> types)
    {
        types = new Dictionary<string, ObjectType>(StringComparer.Ordinal);
        ObjectTypes all;
        try
        {
            all = layer.ObjectTypes;
        }
        catch (COMException)
        {
            return false;
        }

        for (int i = 0; i < all.Count; i++)
        {
            var type = all.GetItemByIndex(i);
            types[type.Name.Trim()] = type;
        }
        return RequiredNames.All(types.ContainsKey);
    }

    static List<Layer> Enumerate(Layers layers)
    {
        var list = new List<Layer>(layers.Count);
        if (layers.Count == 0)
            return list;

        var items = (ILayers)layers;
        short start = 0;
        try
        {
            if (items[0] == null)
                start = 1;
        }
        catch (Exception)
        {
            start = 1;
        }

        for (short i = start; i < start + layers.Count; i++)
            list.Add(items[i]);
        return list;
    }
}
