using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZuluLib;

namespace ZuluMcp.Model;

static class Labels
{
    public static JsonObject List(Zulu.IZulu zulu)
    {
        var (map, heat) = Open(zulu);
        var variants = (ILabelLayers)heat.Layer.LabelLayers;
        var rows = new JsonArray();
        for (int i = 0; i < variants.Count; i++)
            rows.Add(Describe(variants[i]));

        return new JsonObject
        {
            ["mapScale"] = ViewScale(map),
            ["count"] = rows.Count,
            ["labels"] = rows,
        };
    }

    public static JsonObject Get(Zulu.IZulu zulu, JsonElement arguments)
    {
        var (map, heat) = Open(zulu);
        var variant = Find(heat.Layer, RequiredInt(arguments, "id"));
        var card = Describe(variant);
        card["mapScale"] = ViewScale(map);
        if (arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty("sys", out var sys)
            && sys.ValueKind != JsonValueKind.Null)
        {
            card["label"] = One(variant, sys.GetInt32());
        }
        return card;
    }

    public static JsonObject Set(Zulu.IZulu zulu, JsonElement arguments, Action<string> log)
    {
        var (_, heat) = Open(zulu);
        if (heat.Layer.IsRemote())
            throw new Mcp.ToolError("серверный слой этой версией не редактируется");

        var variant = Find(heat.Layer, RequiredInt(arguments, "id"));
        bool changed = false;
        if (OptionalNumber(arguments, "basicScale") is double basic)
        {
            if (basic <= 0 || !double.IsFinite(basic))
                throw new Mcp.ToolError("Масштаб 1:1 должен быть больше нуля.");
            variant.BasicScale = basic;
            changed = true;
        }
        if (OptionalBool(arguments, "scaleLimited") is bool limited)
        {
            variant.ScaleLimited = limited;
            changed = true;
        }
        if (OptionalBool(arguments, "enable") is bool enabled)
        {
            variant.Enable = enabled;
            changed = true;
        }
        changed |= ApplyRange(variant, arguments, "minScale", true);
        changed |= ApplyRange(variant, arguments, "maxScale", false);
        if (!changed)
            throw new Mcp.ToolError("Нечего записывать.");
        if (!variant.Update())
            throw new Mcp.ToolError("Вариант надписей не обновился.");

        log($"надпись {variant.Id} «{variant.UserName}» масштаб 1:1={Show(variant.BasicScale)} ограничение={variant.ScaleLimited}");
        return Describe(variant);
    }

    public static JsonObject Move(Zulu.IZulu zulu, JsonElement arguments, Action<string> log)
    {
        var (_, heat) = Open(zulu);
        if (heat.Layer.IsRemote())
            throw new Mcp.ToolError("серверный слой этой версией не редактируется");

        int id = RequiredInt(arguments, "id");
        int sys = RequiredInt(arguments, "sys");
        double dx = Finite(arguments, "dx");
        double dy = Finite(arguments, "dy");
        var variant = Find(heat.Layer, id);
        var labels = (IZLabels)variant.Labels;
        if (!labels.MoveLabel(sys, dx, dy))
            throw new Mcp.ToolError($"Бирка объекта {sys} не сдвинулась.");
        if (!variant.Update())
            throw new Mcp.ToolError("Вариант надписей не обновился.");

        log($"бирка {id} объекта {sys} сдвиг ({Show(dx)}, {Show(dy)})");
        var card = Describe(variant);
        card["label"] = One(variant, sys);
        return card;
    }

    static bool ApplyRange(LabelLayer variant, JsonElement arguments, string name, bool minimum)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var value))
            return false;
        if (value.ValueKind == JsonValueKind.Null)
        {
            if (minimum)
                variant.UseMinScale = false;
            else
                variant.UseMaxScale = false;
            return true;
        }
        if (value.ValueKind != JsonValueKind.Number)
            throw new Mcp.ToolError($"Поле {name} должно быть числом.");
        double scale = value.GetDouble();
        if (scale <= 0 || !double.IsFinite(scale))
            throw new Mcp.ToolError($"Поле {name} должно быть больше нуля.");
        if (minimum)
        {
            variant.UseMinScale = true;
            variant.SetMinScale(scale);
        }
        else
        {
            variant.UseMaxScale = true;
            variant.SetMaxScale(scale);
        }
        return true;
    }

    static JsonObject Describe(LabelLayer variant)
    {
        var fields = new JsonArray();
        var all = (ILabelFields)variant.LabelFields;
        for (int i = 0; i < all.Count; i++)
        {
            var field = all[i];
            fields.Add(new JsonObject
            {
                ["name"] = field.FieldName ?? "",
                ["prefix"] = field.Prefix ?? "",
                ["postfix"] = field.Postfix ?? "",
            });
        }

        return new JsonObject
        {
            ["id"] = variant.Id,
            ["name"] = variant.UserName ?? "",
            ["typeId"] = variant.TypeID,
            ["enable"] = variant.Enable,
            ["basicScale"] = variant.BasicScale,
            ["scaleLimited"] = variant.ScaleLimited,
            ["useMinScale"] = variant.UseMinScale,
            ["minScale"] = variant.GetMinScale(),
            ["useMaxScale"] = variant.UseMaxScale,
            ["maxScale"] = variant.GetMaxScale(),
            ["fields"] = fields,
        };
    }

    static JsonNode One(LabelLayer variant, int sys)
    {
        try
        {
            var label = ((IZLabels)variant.Labels).get_Item(sys);
            if (label == null || label.ElemID != sys)
                return JsonNode.Parse("null")!;
            var snap = label.SnapPoint;
            var center = label.CenterPoint;
            return new JsonObject
            {
                ["sys"] = label.ElemID,
                ["visible"] = label.Visible,
                ["angle"] = label.Angle,
                ["snapX"] = snap.X,
                ["snapY"] = snap.Y,
                ["centerX"] = center.X,
                ["centerY"] = center.Y,
            };
        }
        catch (Exception)
        {
            return JsonNode.Parse("null")!;
        }
    }

    static LabelLayer Find(Layer layer, int id)
    {
        var variants = (ILabelLayers)layer.LabelLayers;
        for (int i = 0; i < variants.Count; i++)
        {
            if (variants[i].Id == id)
                return variants[i];
        }
        throw new Mcp.ToolError($"Нет варианта надписей {id}.");
    }

    static double ViewScale(MapDoc map)
    {
        var views = (IMapViews)map.Views;
        return views.Active.MapScale;
    }

    static (MapDoc map, HeatLayer heat) Open(Zulu.IZulu zulu)
    {
        var map = zulu.ActiveMapDoc ?? throw new Mcp.ToolError("Нет активной карты.");
        return (map, HeatLayer.Require(map));
    }

    static int RequiredInt(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(name, out var value)
            || !value.TryGetInt32(out int number))
            throw new Mcp.ToolError($"Нет {name}.");
        return number;
    }

    static double Finite(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.Number)
            throw new Mcp.ToolError($"Нет {name}.");
        double number = value.GetDouble();
        if (!double.IsFinite(number))
            throw new Mcp.ToolError($"Поле {name} не число.");
        return number;
    }

    static double? OptionalNumber(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.Number)
            throw new Mcp.ToolError($"Поле {name} должно быть числом.");
        return value.GetDouble();
    }

    static bool? OptionalBool(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new Mcp.ToolError($"Поле {name} должно быть да или нет.");
        return value.GetBoolean();
    }

    static string Show(double value) => value.ToString(CultureInfo.InvariantCulture);
}
