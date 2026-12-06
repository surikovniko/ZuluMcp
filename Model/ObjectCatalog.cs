using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zb;
using ZuluLib;

namespace ZuluMcp.Model;

static class ObjectCatalog
{
    public static JsonObject List(Zulu.IZulu zulu, JsonElement arguments)
    {
        var heat = Open(zulu, arguments);
        int? typeFilter = OptionalInt(arguments, "typeId");
        var keys = (IElementKeys)heat.Layer.ElementKeys;
        var objects = new JsonArray();
        var databases = new Dictionary<int, Semantics>();
        for (int i = 1; i <= keys.Count; i++)
        {
            int sys = keys[i];
            var element = ElementOf(heat.Layer, sys);
            if (element == null)
                continue;
            if (typeFilter != null && element.TypeID != typeFilter)
                continue;
            objects.Add(Brief(heat.Layer, element, databases));
        }

        return new JsonObject
        {
            ["count"] = objects.Count,
            ["keyCount"] = keys.Count,
            ["objects"] = objects,
        };
    }

    public static JsonObject Get(Zulu.IZulu zulu, JsonElement arguments)
    {
        int sys = RequiredInt(arguments, "sys");
        var heat = Open(zulu, arguments);
        var element = ElementOf(heat.Layer, sys)
            ?? throw new Mcp.ToolError($"Нет объекта Sys {sys}.");
        return Card(heat.Layer, element);
    }

    public static JsonObject GetGeo(Zulu.IZulu zulu, JsonElement arguments)
    {
        int sys = RequiredInt(arguments, "sys");
        var map = zulu.ActiveMapDoc ?? throw new Mcp.ToolError("Нет активной карты.");
        var heat = HeatLayer.Require(map, HeatLayer.LayerName(arguments));
        var element = ElementOf(heat.Layer, sys)
            ?? throw new Mcp.ToolError($"Нет объекта Sys {sys}.");
        var (crs, crsFrom) = CrsOf(heat.Layer, map);

        var card = new JsonObject
        {
            ["sys"] = element.Key,
            ["typeId"] = element.TypeID,
            ["typeName"] = element.get_Type().Name.Trim(),
            ["graph"] = Graph(element.GraphType),
            ["crs"] = crsFrom,
            ["projection"] = crs.ProjectionType.ToString(),
        };

        if (element.GraphType == eElemGraphType.eGraphTypeTypedSymbol)
        {
            element.GetXY(out double x, out double y);
            var (lat, lon) = Degrees(crs, x, y);
            card["x"] = x;
            card["y"] = y;
            card["lat"] = lat;
            card["lon"] = lon;
            return card;
        }

        if (element.GraphType == eElemGraphType.eGraphTypeTypedPolyline)
        {
            var line = element.PolyLine;
            var points = new JsonArray();
            if (line != null)
            {
                for (int i = 1; i <= line.NumTops; i++)
                {
                    double x = line.GetX(i);
                    double y = line.GetY(i);
                    var (lat, lon) = Degrees(crs, x, y);
                    points.Add(new JsonObject
                    {
                        ["x"] = x,
                        ["y"] = y,
                        ["lat"] = lat,
                        ["lon"] = lon,
                    });
                }
            }
            card["points"] = points;
            return card;
        }

        throw new Mcp.ToolError("Для этого типа географические координаты не читаются.");
    }

    public static JsonObject SetFields(Zulu.IZulu zulu, JsonElement arguments)
    {
        HeatLayer.RejectIfRemote(zulu, arguments);
        int sys = RequiredInt(arguments, "sys");
        var fields = ReadFields(arguments);
        if (fields.Count == 0)
            throw new Mcp.ToolError("Нечего записывать.");

        var heat = Open(zulu, arguments);
        var element = ElementOf(heat.Layer, sys)
            ?? throw new Mcp.ToolError($"Нет объекта Sys {sys}.");
        string typeName = element.get_Type().Name.Trim();
        if (element.GraphType is not (eElemGraphType.eGraphTypeTypedSymbol or eElemGraphType.eGraphTypeTypedPolyline))
            throw new Mcp.ToolError("Для этого типа запись в первой версии не открыта.");

        var db = Semantics.Open(heat.Layer, element.get_Type().BaseID, sys, requireRow: false);
        db.EnsureBlank(sys);
        var echo = db.Write(sys, typeName, fields);
        var values = new JsonObject();
        foreach (var (name, value) in echo)
            values[name] = JsonValues.FromCom(value);

        return new JsonObject
        {
            ["sys"] = sys,
            ["typeId"] = element.TypeID,
            ["written"] = fields.Count,
            ["values"] = values,
        };
    }

    public static JsonObject DeleteRecord(Zulu.IZulu zulu, JsonElement arguments, Action<string> log)
    {
        HeatLayer.RejectIfRemote(zulu, arguments);
        int sys = RequiredInt(arguments, "sys");
        int typeId = RequiredInt(arguments, "typeId");
        if (sys < 1)
            throw new Mcp.ToolError("Нет записи с таким Sys.");

        var heat = Open(zulu, arguments);
        var type = TypeById(heat.Layer, typeId);
        string typeName = type.Name.Trim();
        int baseId = type.BaseID;
        if (baseId == 0)
            throw new Mcp.ToolError($"У типа «{typeName}» нет базы.");

        var db = Semantics.Open(heat.Layer, baseId, sys, requireRow: false);
        db.Delete(sys);
        log($"DeleteBaseRecord sys={sys} typeId={typeId} «{typeName}» baseId={baseId}");
        return new JsonObject
        {
            ["sys"] = sys,
            ["typeId"] = typeId,
            ["typeName"] = typeName,
        };
    }

    static JsonObject Brief(Layer layer, Element element, Dictionary<int, Semantics> databases)
    {
        string typeName = element.get_Type().Name.Trim();
        var row = new JsonObject
        {
            ["sys"] = element.Key,
            ["typeId"] = element.TypeID,
            ["typeName"] = typeName,
            ["modeId"] = element.ModeId,
            ["modeName"] = element.get_Mode().Name,
            ["graph"] = Graph(element.GraphType),
        };

        var db = Database(layer, element, databases);
        var ds = db?.Read(element.Key);
        try
        {
            if (ds != null)
            {
                object? name = db!.Value(ds, "Name");
                if (name is string text && text.Length > 0)
                    row["name"] = text;
            }
        }
        finally
        {
            Semantics.Release(ds);
        }

        if (typeName == "Участки")
            Ends(layer, element.Key, row);
        return row;
    }

    static JsonObject Card(Layer layer, Element element)
    {
        string typeName = element.get_Type().Name.Trim();
        var card = new JsonObject
        {
            ["sys"] = element.Key,
            ["typeId"] = element.TypeID,
            ["typeName"] = typeName,
            ["modeId"] = element.ModeId,
            ["modeName"] = element.get_Mode().Name,
            ["graph"] = Graph(element.GraphType),
        };

        if (element.GraphType == eElemGraphType.eGraphTypeTypedSymbol)
        {
            element.GetXY(out double x, out double y);
            card["x"] = x;
            card["y"] = y;
        }
        else if (element.GraphType == eElemGraphType.eGraphTypeTypedPolyline)
        {
            card["points"] = Points(element.PolyLine);
            Ends(layer, element.Key, card);
        }

        card["incident"] = Incident(layer, element.Key);
        var db = Semantics.Open(layer, element.get_Type().BaseID, element.Key, requireRow: false);
        var ds = db.Read(element.Key);
        if (ds == null)
        {
            card["semantics"] = JsonNode.Parse("null");
            return card;
        }

        try
        {
            var fields = new JsonArray();
            for (int i = 0; i < ds.FieldCount; i++)
            {
                var info = ds.GetFieldInfo(i);
                string name = ds.GetFieldDef(i).Name;
                fields.Add(new JsonObject
                {
                    ["name"] = name,
                    ["title"] = info.UserName ?? "",
                    ["value"] = JsonValues.FromCom(Semantics.Unwrap(ds.GetFieldValueVar(i))) ?? JsonNode.Parse("null"),
                    ["display"] = db.Display(ds, i),
                    ["writable"] = FieldPolicy.IsWritable(typeName, name, info),
                });
            }
            card["fields"] = fields;
            return card;
        }
        finally
        {
            Semantics.Release(ds);
        }
    }

    static JsonArray Points(PolyLine? line)
    {
        var points = new JsonArray();
        if (line == null)
            return points;
        for (int i = 1; i <= line.NumTops; i++)
        {
            points.Add(new JsonObject
            {
                ["x"] = line.GetX(i),
                ["y"] = line.GetY(i),
            });
        }
        return points;
    }

    static void Ends(Layer layer, int sys, JsonObject row)
    {
        try
        {
            var network = layer.NetworkObjects[eNetworkObjectFilter.eNetworkAll];
            var item = network.GetItemByKey(sys);
            if (item == null)
                return;
            row["fromSys"] = item.KeyBegin;
            row["toSys"] = item.KeyEnd;
        }
        catch (COMException)
        {
        }
    }

    static JsonArray Incident(Layer layer, int sys)
    {
        var rows = new JsonArray();
        AddIncident(rows, layer, sys, eIncidentRelationship.eIncidentIncoming, "in");
        AddIncident(rows, layer, sys, eIncidentRelationship.eIncidentOutcoming, "out");
        return rows;
    }

    static void AddIncident(JsonArray rows, Layer layer, int sys, eIncidentRelationship relation, string name)
    {
        try
        {
            var network = layer.NetworkObjects[eNetworkObjectFilter.eNetworkAll];
            var keys = (IElementKeys)network.GetIncidentKeys(sys, relation);
            for (int i = 1; i <= keys.Count; i++)
            {
                var element = ElementOf(layer, keys[i]);
                if (element != null)
                    rows.Add(Link(element, name));
            }
        }
        catch (COMException)
        {
        }
    }

    static JsonObject Link(Element element, string relation) => new()
    {
        ["sys"] = element.Key,
        ["typeId"] = element.TypeID,
        ["relation"] = relation,
    };

    static Semantics? Database(Layer layer, Element element, Dictionary<int, Semantics> databases)
    {
        int baseId = element.get_Type().BaseID;
        if (databases.TryGetValue(baseId, out var cached))
            return cached;
        try
        {
            var opened = Semantics.Open(layer, baseId, element.Key);
            databases[baseId] = opened;
            return opened;
        }
        catch (COMException)
        {
            return null;
        }
    }

    static ObjectType TypeById(Layer layer, int typeId)
    {
        var all = layer.ObjectTypes;
        for (int i = 0; i < all.Count; i++)
        {
            var type = all.GetItemByIndex(i);
            if (type.Id == typeId)
                return type;
        }
        throw new Mcp.ToolError($"Нет типа {typeId}.");
    }

    static Element? ElementOf(Layer layer, int sys)
    {
        try
        {
            var element = ((IElements)layer.Elements).GetElement(sys);
            if (element == null || element.Key != sys)
                return null;
            _ = element.get_Type().Name;
            return element;
        }
        catch (Exception)
        {
            return null;
        }
    }

    static (CRS crs, string from) CrsOf(Layer layer, MapDoc map)
    {
        var own = layer.GetCRS();
        if (own.ProjectionType != eProjectionType.eProjPlan)
            return (own, "layer");
        var mapCrs = map.GetCRS();
        if (mapCrs.ProjectionType != eProjectionType.eProjPlan)
            return (mapCrs, "map");
        throw new Mcp.ToolError("У слоя и карты нет системы координат, широту и долготу посчитать нельзя.");
    }

    static (double lat, double lon) Degrees(CRS crs, double x, double y)
    {
        if (crs.ProjectionType is eProjectionType.eProjLatLon or eProjectionType.eProjLatLonGlobular)
            return (x, y);

        ZPoint point;
        try
        {
            point = crs.GetInverse(x, y);
        }
        catch (COMException)
        {
            throw new Mcp.ToolError("Точку не перевести в широту и долготу.");
        }

        if (point == null || !point.IsValid())
            throw new Mcp.ToolError("Точку не перевести в широту и долготу.");
        return (point.X, point.Y);
    }

    static HeatLayer Open(Zulu.IZulu zulu, JsonElement arguments)
    {
        var map = zulu.ActiveMapDoc ?? throw new Mcp.ToolError("Нет активной карты.");
        return HeatLayer.Require(map, HeatLayer.LayerName(arguments));
    }

    static string Graph(eElemGraphType graph) => graph switch
    {
        eElemGraphType.eGraphTypeTypedSymbol => "symbol",
        eElemGraphType.eGraphTypeTypedPolyline => "polyline",
        _ => ((int)graph).ToString(CultureInfo.InvariantCulture),
    };

    static int RequiredInt(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(name, out var value)
            || !value.TryGetInt32(out int number))
            throw new Mcp.ToolError($"Нет {name}.");
        return number;
    }

    static int? OptionalInt(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
            return null;
        if (!value.TryGetInt32(out int number))
            throw new Mcp.ToolError($"Поле {name} должно быть целым.");
        return number;
    }

    static Dictionary<string, object?> ReadFields(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("fields", out var fields)
            || fields.ValueKind != JsonValueKind.Object)
            throw new Mcp.ToolError("Нечего записывать.");

        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in fields.EnumerateObject())
            result[property.Name] = Box(property.Value);
        return result;
    }

    static object? Box(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number when value.TryGetInt32(out int integer) => integer,
        JsonValueKind.Number => value.GetDouble(),
        _ => throw new Mcp.ToolError("Поле передано не числом и не строкой."),
    };
}

static class JsonValues
{
    public static JsonNode? FromCom(object? value)
    {
        value = Semantics.Unwrap(value);
        if (value == null)
            return null;
        if (value is bool flag)
            return flag;
        if (value is string text)
            return text;
        if (value is byte or sbyte or short or ushort or int or uint or long or ulong)
            return JsonValue.Create(Convert.ToInt64(value, CultureInfo.InvariantCulture));
        if (value is float or double or decimal)
            return JsonValue.Create(Convert.ToDouble(value, CultureInfo.InvariantCulture));
        return value.ToString();
    }
}
