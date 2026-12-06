using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ZuluLib;

namespace ZuluMcp.Model;

static class Geometry
{
    // Камера ТК1 (Sys 10) на копии: GetXY (10514252.54, 3770154.30).
    // Самый короткий участок на плане — Sys 13, 11.05. Допуск меньше этой длины.
    public const double Snap = 0.01;

    static readonly string[] SymbolTypes = { "Узел", "Потребитель", "Задвижка" };
    static bool _noted;

    public static JsonObject AddSection(Zulu.IZulu zulu, JsonElement arguments, Action<string> log)
    {
        int fromSys = RequiredInt(arguments, "fromSys");
        int toSys = RequiredInt(arguments, "toSys");
        if (fromSys == toSys)
            throw new Mcp.ToolError("Концы участка должны быть разными объектами.");
        string? modeName = OptionalString(arguments, "mode") ?? "Включен";
        var fields = OptionalFields(arguments);

        var (map, heat) = Open(zulu, arguments);
        var from = Symbol(heat.Layer, fromSys);
        var to = Symbol(heat.Layer, toSys);
        var mode = FindMode(heat.Types["Участки"], modeName);

        return LayerEdit.Run(map, heat.Layer, log, 0, () =>
        {
            from.GetXY(out double x1, out double y1);
            to.GetXY(out double x2, out double y2);
            var line = new PolyLine();
            line.AddPoint(x1, y1);
            line.AddPoint(x2, y2);

            int sys = heat.Layer.AddPolyLine(line, mode.ElemStyle, heat.Types["Участки"].Id, mode.Id);
            if (sys < 0)
                throw new Mcp.ToolError(string.IsNullOrWhiteSpace(heat.Layer.GetLastErrorString())
                    ? "Участок не создан."
                    : heat.Layer.GetLastErrorString());

            var bound = Ends(heat.Layer, sys);
            log($"AddPolyLine sys={sys} KeyBegin={bound.from} KeyEnd={bound.to}");
            if (bound.from != fromSys || bound.to != toSys)
                throw new Mcp.ToolError($"Участок {sys} создан, концы к узлам не привязались.");

            WriteNew(heat.Layer, sys, "Участки", fields);
            if (fields == null || !fields.ContainsKey("L"))
            {
                object? length = Field(heat.Layer, Element(heat.Layer, sys), "L");
                log(length == null
                    ? $"участок {sys}: L пусто, слой сам длину не записал"
                    : $"участок {sys}: L={Show(length)} проставил слой, это api");
            }
            return new JsonObject
            {
                ["sys"] = sys,
                ["fromSys"] = fromSys,
                ["toSys"] = toSys,
                ["how"] = "api",
            };
        });
    }

    public static JsonObject AddSymbol(Zulu.IZulu zulu, JsonElement arguments, Action<string> log)
    {
        int typeId = RequiredInt(arguments, "typeId");
        double x = Finite(arguments, "x");
        double y = Finite(arguments, "y");
        var fields = OptionalFields(arguments);

        var (map, heat) = Open(zulu, arguments);
        var type = TypeById(heat, typeId);
        string typeName = type.Name.Trim();
        if (typeName is "Источник" or "Участки")
            throw new Mcp.ToolError("Источник и участок этой командой не создаются.");
        if (!SymbolTypes.Contains(typeName))
            throw new Mcp.ToolError("Для этого типа запись в первой версии не открыта.");

        string? modeName = OptionalString(arguments, "mode");
        var mode = modeName == null
            ? ((IObjectModes)type.Modes)[1]
            : FindMode(type, modeName);

        int near = Closest(heat.Layer, x, y);
        if (near > 0)
            throw new Mcp.ToolError($"Точка ближе допуска {Snap.ToString(CultureInfo.InvariantCulture)} к объекту {near}.");

        return LayerEdit.Run(map, heat.Layer, log, 0, () =>
        {
            int sys = heat.Layer.AddSymbol(x, y, type.Id, mode.Id);
            if (sys < 0)
                throw new Mcp.ToolError(string.IsNullOrWhiteSpace(heat.Layer.GetLastErrorString())
                    ? "Символ не создан."
                    : heat.Layer.GetLastErrorString());

            var created = Element(heat.Layer, sys)
                ?? throw new Mcp.ToolError($"Символ {sys} не читается.");
            created.GetXY(out double xr, out double yr);
            log($"AddSymbol sys={sys} в ({xr.ToString(CultureInfo.InvariantCulture)}, {yr.ToString(CultureInfo.InvariantCulture)})");
            if (xr != x || yr != y)
                throw new Mcp.ToolError($"Символ {sys} встал в ({xr}, {yr}), а не в ({x}, {y}).");

            WriteNew(heat.Layer, sys, typeName, fields);
            return new JsonObject
            {
                ["sys"] = sys,
                ["typeId"] = type.Id,
                ["modeId"] = mode.Id,
                ["x"] = xr,
                ["y"] = yr,
                ["how"] = "api",
            };
        });
    }

    public static JsonObject MoveNode(Zulu.IZulu zulu, JsonElement arguments, Action<string> log)
    {
        int sys = RequiredInt(arguments, "sys");
        double x = Finite(arguments, "x");
        double y = Finite(arguments, "y");

        var (map, heat) = Open(zulu, arguments);
        var element = Symbol(heat.Layer, sys);
        string typeName = element.get_Type().Name.Trim();
        if (!SymbolTypes.Contains(typeName))
            throw new Mcp.ToolError("Участок этой командой не двигается.");

        var linked = SectionsTouching(heat.Layer, sys);

        return LayerEdit.Run(map, heat.Layer, log, sys, () =>
        {
            element.GetXY(out double x0, out double y0);
            element.Shift(x - x0, y - y0, true, 0);
            element.GetXY(out double xr, out double yr);
            log($"Shift sys={sys} в ({xr.ToString(CultureInfo.InvariantCulture)}, {yr.ToString(CultureInfo.InvariantCulture)})");

            foreach (int section in linked)
            {
                var ends = Ends(heat.Layer, section);
                bool still = ends.from == sys || ends.to == sys;
                var line = Element(heat.Layer, section)?.PolyLine;
                bool vertex = line != null && VertexAt(line, ends, sys, xr, yr);
                log($"участок {section} KeyBegin={ends.from} KeyEnd={ends.to} вершина={(vertex ? "совпала" : "разъехалась")}");
                if (!still || !vertex)
                    throw new Mcp.ToolError("Перенос не утащил участки.");
            }

            return new JsonObject
            {
                ["sys"] = sys,
                ["x"] = xr,
                ["y"] = yr,
                ["how"] = "api",
            };
        });
    }

    public static JsonObject InsertNode(Zulu.IZulu zulu, JsonElement arguments, Action<string> log)
    {
        int sectionSys = RequiredInt(arguments, "sectionSys");
        double x = Finite(arguments, "x");
        double y = Finite(arguments, "y");
        int typeId = RequiredInt(arguments, "typeId");
        var fields = OptionalFields(arguments);

        var (map, heat) = Open(zulu, arguments);
        var section = Element(heat.Layer, sectionSys)
            ?? throw new Mcp.ToolError($"Нет объекта Sys {sectionSys}.");
        if (section.get_Type().Name.Trim() != "Участки" || section.GraphType != eElemGraphType.eGraphTypeTypedPolyline)
            throw new Mcp.ToolError("Врезать можно только в участок.");

        var type = TypeById(heat, typeId);
        string typeName = type.Name.Trim();
        if (!SymbolTypes.Contains(typeName))
            throw new Mcp.ToolError("Для этого типа запись в первой версии не открыта.");
        string? modeName = OptionalString(arguments, "mode");
        var mode = modeName == null ? ((IObjectModes)type.Modes)[1] : FindMode(type, modeName);

        var line = section.PolyLine ?? throw new Mcp.ToolError("У участка нет ломаной.");
        var hit = ClosestSegment(line, x, y);
        if (hit.distance > Snap)
            throw new Mcp.ToolError("Точка не на участке.");

        var beforeEnds = Ends(heat.Layer, sectionSys);
        object? storedLength = Field(heat.Layer, section, "L");
        var beforeKeys = Keys(heat.Layer);

        return LayerEdit.Run(map, heat.Layer, log, sectionSys, () =>
        {
            int symbolSys = heat.Layer.InsertSymbol(sectionSys, hit.segment, 0, x, y, type.Id, mode.Id);
            if (symbolSys < 0)
                throw new Mcp.ToolError(string.IsNullOrWhiteSpace(heat.Layer.GetLastErrorString())
                    ? "Врезка не выполнена."
                    : heat.Layer.GetLastErrorString());

            var added = Keys(heat.Layer).Except(beforeKeys).ToArray();
            int other = added.FirstOrDefault(id => id != symbolSys);
            var left = Ends(heat.Layer, sectionSys);
            var right = other == 0 ? (from: 0, to: 0) : Ends(heat.Layer, other);
            log($"InsertSymbol symbol={symbolSys} half={other} " +
                $"старый {left.from}->{left.to} L={Show(Field(heat.Layer, Element(heat.Layer, sectionSys), "L"))} " +
                $"новый {right.from}->{right.to} L={Show(Field(heat.Layer, Element(heat.Layer, other), "L"))} " +
                $"было L={Show(storedLength)} концы {beforeEnds.from}->{beforeEnds.to}");

            bool linked = other != 0
                && ((left.from == beforeEnds.from && left.to == symbolSys && right.from == symbolSys && right.to == beforeEnds.to)
                    || (right.from == beforeEnds.from && right.to == symbolSys && left.from == symbolSys && left.to == beforeEnds.to));
            if (!linked)
                throw new Mcp.ToolError($"Врезка {symbolSys} не собрала два участка с узлом между ними.");

            WriteNew(heat.Layer, symbolSys, typeName, fields);
            return new JsonObject
            {
                ["sys"] = symbolSys,
                ["leftSys"] = sectionSys,
                ["rightSys"] = other,
                ["how"] = "api",
            };
        });
    }

    public static JsonObject DeleteObject(Zulu.IZulu zulu, JsonElement arguments, Action<string> log)
    {
        int sys = RequiredInt(arguments, "sys");
        var (map, heat) = Open(zulu, arguments);
        var element = Element(heat.Layer, sys)
            ?? throw new Mcp.ToolError($"Нет объекта Sys {sys}.");
        var fork = Fork(heat.Layer, element);

        return LayerEdit.Run(map, heat.Layer, log, 0, () =>
        {
            if (fork != null)
                return Exclude(heat.Layer, element, fork.Value, log);

            int code = heat.Layer.DeleteElement(sys);
            var still = Element(heat.Layer, sys);
            log($"DeleteElement sys={sys} code={code} остался={(still != null)}");
            if (still != null)
                throw new Mcp.ToolError(string.IsNullOrWhiteSpace(heat.Layer.GetLastErrorString())
                    ? "Объект не удалён."
                    : heat.Layer.GetLastErrorString());
            return new JsonObject { ["sys"] = sys, ["how"] = "api" };
        });
    }

    static JsonObject Exclude(Layer layer, Element element, (int a, int b) fork, Action<string> log)
    {
        var left = Ends(layer, fork.a);
        var right = Ends(layer, fork.b);
        object? la = Field(layer, Element(layer, fork.a), "L");
        object? lb = Field(layer, Element(layer, fork.b), "L");
        int code = layer.ExcludeSymbol(element.Key);
        bool gone = Element(layer, element.Key) == null;
        bool a = Element(layer, fork.a) != null;
        bool b = Element(layer, fork.b) != null;
        log($"ExcludeSymbol sys={element.Key} code={code} символ={(gone ? "исчез" : "на месте")} " +
            $"участки {fork.a}={(a ? "есть" : "нет")} {fork.b}={(b ? "есть" : "нет")} " +
            $"L {Show(la)}+{Show(lb)}");
        if (!gone)
            throw new Mcp.ToolError("ExcludeSymbol не убрал символ.");

        int kept = a ? fork.a : b ? fork.b : 0;
        if (kept == 0)
            throw new Mcp.ToolError("ExcludeSymbol убрал оба участка и не оставил один.");
        var ends = Ends(layer, kept);
        object? mergedLength = Field(layer, Element(layer, kept), "L");
        log($"склейка sys={kept} KeyBegin={ends.from} KeyEnd={ends.to} L={Show(mergedLength)}");
        if (Number(la) is double da && Number(lb) is double db && Number(mergedLength) is double merged)
            log(Math.Abs(merged - (da + db)) < 0.000001 ? "сумма L сошлась" : "сумма L не сошлась");
        return new JsonObject
        {
            ["sys"] = element.Key,
            ["mergedSys"] = kept,
            ["how"] = "api",
        };
    }

    static (int a, int b)? Fork(Layer layer, Element element)
    {
        if (element.GraphType != eElemGraphType.eGraphTypeTypedSymbol)
            return null;
        var touching = SectionsTouching(layer, element.Key);
        if (touching.Count != 2)
            return null;
        return (touching[0], touching[1]);
    }

    static void WriteNew(Layer layer, int sys, string typeName, Dictionary<string, object?>? fields)
    {
        var element = Element(layer, sys) ?? throw new Mcp.ToolError($"Нет объекта Sys {sys}.");
        var db = Semantics.Open(layer, element.get_Type().BaseID, sys, requireRow: false);
        db.EnsureBlank(sys);
        if (fields != null && fields.Count > 0)
            db.Write(sys, typeName, fields);
    }

    static void Note(Layer layer, Action<string> log)
    {
        if (_noted)
            return;
        _noted = true;

        Element? camera = null;
        double shortest = double.MaxValue;
        int shortestSys = 0;
        var keys = (IElementKeys)layer.ElementKeys;
        for (int i = 1; i <= keys.Count; i++)
        {
            var element = Element(layer, keys[i]);
            if (element == null)
                continue;
            if (camera == null
                && element.get_Type().Name.Trim() == "Узел"
                && element.get_Mode().Name.Trim() == "Тепловая камера")
                camera = element;
            if (element.GraphType != eElemGraphType.eGraphTypeTypedPolyline || element.PolyLine == null)
                continue;
            double length = PlanLength(element.PolyLine);
            if (length > 0 && length < shortest)
            {
                shortest = length;
                shortestSys = element.Key;
            }
        }

        if (camera != null)
        {
            camera.GetXY(out double x, out double y);
            log($"камера Sys {camera.Key} GetXY ({x.ToString(CultureInfo.InvariantCulture)}, {y.ToString(CultureInfo.InvariantCulture)})");
        }
        if (shortestSys != 0)
            log($"самый короткий участок Sys {shortestSys} длина плана {shortest.ToString(CultureInfo.InvariantCulture)}");
        log($"допуск соседства {Snap.ToString(CultureInfo.InvariantCulture)}");
    }

    static double PlanLength(PolyLine line)
    {
        double sum = 0;
        for (int i = 1; i < line.NumTops; i++)
        {
            double dx = line.GetX(i + 1) - line.GetX(i);
            double dy = line.GetY(i + 1) - line.GetY(i);
            sum += Math.Sqrt(dx * dx + dy * dy);
        }
        return sum;
    }

    static (int segment, double distance) ClosestSegment(PolyLine line, double x, double y)
    {
        int best = 0;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < line.NumTops - 1; i++)
        {
            double distance = SegmentDistance(
                x, y,
                line.GetX(i + 1), line.GetY(i + 1),
                line.GetX(i + 2), line.GetY(i + 2));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return (best, bestDistance);
    }

    static double SegmentDistance(double x, double y, double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double length2 = dx * dx + dy * dy;
        if (length2 == 0)
            return Math.Sqrt((x - x1) * (x - x1) + (y - y1) * (y - y1));
        double t = ((x - x1) * dx + (y - y1) * dy) / length2;
        t = Math.Clamp(t, 0, 1);
        double px = x1 + t * dx;
        double py = y1 + t * dy;
        return Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
    }

    static bool VertexAt(PolyLine line, (int from, int to) ends, int sys, double x, double y)
    {
        int index = ends.from == sys ? 1 : ends.to == sys ? line.NumTops : 0;
        if (index == 0)
            return false;
        return Math.Abs(line.GetX(index) - x) <= Snap && Math.Abs(line.GetY(index) - y) <= Snap;
    }

    static List<int> SectionsTouching(Layer layer, int sys)
    {
        var list = new List<int>();
        var keys = (IElementKeys)layer.ElementKeys;
        for (int i = 1; i <= keys.Count; i++)
        {
            int key = keys[i];
            var element = Element(layer, key);
            if (element == null || element.get_Type().Name.Trim() != "Участки")
                continue;
            var ends = Ends(layer, key);
            if (ends.from == sys || ends.to == sys)
                list.Add(key);
        }
        return list;
    }

    static (int from, int to) Ends(Layer layer, int sys)
    {
        try
        {
            var item = layer.NetworkObjects[eNetworkObjectFilter.eNetworkArcs].GetItemByKey(sys);
            if (item == null)
                return (0, 0);
            return (item.KeyBegin, item.KeyEnd);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return (0, 0);
        }
    }

    static object? Field(Layer layer, Element? element, string name)
    {
        if (element == null)
            return null;
        try
        {
            var db = Semantics.Open(layer, element.get_Type().BaseID, element.Key);
            var row = db.Read(element.Key);
            try
            {
                return row == null ? null : db.Value(row, name);
            }
            finally
            {
                Semantics.Release(row);
            }
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    static string Show(object? value) => value == null ? "пусто" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "пусто";

    static double? Number(object? value)
    {
        if (value is byte or short or int or long or float or double or decimal)
            return Convert.ToDouble(value, CultureInfo.InvariantCulture);
        return null;
    }

    static int Closest(Layer layer, double x, double y)
    {
        try
        {
            return layer.GetClosestElementByXY(x, y, Snap, false, new ZPoint());
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return 0;
        }
    }

    static HashSet<int> Keys(Layer layer)
    {
        var keys = (IElementKeys)layer.ElementKeys;
        var set = new HashSet<int>();
        for (int i = 1; i <= keys.Count; i++)
            set.Add(keys[i]);
        return set;
    }

    static Element Symbol(Layer layer, int sys)
    {
        var element = Element(layer, sys) ?? throw new Mcp.ToolError($"Нет объекта Sys {sys}.");
        if (element.GraphType != eElemGraphType.eGraphTypeTypedSymbol)
            throw new Mcp.ToolError($"Объект {sys} не символ.");
        return element;
    }

    static Element? Element(Layer layer, int sys)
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

    static ObjectType TypeById(HeatLayer heat, int typeId)
    {
        foreach (var type in heat.Types.Values)
        {
            if (type.Id == typeId)
                return type;
        }
        throw new Mcp.ToolError($"На слое нет типа {typeId}.");
    }

    static ObjectMode FindMode(ObjectType type, string name)
    {
        var modes = (IObjectModes)type.Modes;
        string wanted = name.Trim();
        for (short i = 1; i <= modes.Count; i++)
        {
            if (modes[i].Name.Trim() == wanted)
                return modes[i];
        }
        throw new Mcp.ToolError($"Нет режима «{name}».");
    }

    static (MapDoc map, HeatLayer heat) Open(Zulu.IZulu zulu, JsonElement arguments)
    {
        var map = zulu.ActiveMapDoc ?? throw new Mcp.ToolError("Нет активной карты.");
        return (map, HeatLayer.Require(map, HeatLayer.LayerName(arguments)));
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

    static string? OptionalString(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(name, out var value)
            || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new Mcp.ToolError($"Поле {name} должно быть строкой.");
        return value.GetString();
    }

    static Dictionary<string, object?>? OptionalFields(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("fields", out var fields)
            || fields.ValueKind == JsonValueKind.Null)
            return null;
        if (fields.ValueKind != JsonValueKind.Object)
            throw new Mcp.ToolError("Нечего записывать.");
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in fields.EnumerateObject())
            result[property.Name] = Box(property.Value);
        if (result.Count == 0)
            throw new Mcp.ToolError("Нечего записывать.");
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

    static class LayerEdit
    {
        public static JsonObject Run(
            MapDoc map, Layer layer, Action<string> log, int keepSys, Func<JsonObject> action)
        {
            if (layer.IsRemote())
                throw new Mcp.ToolError("серверный слой этой версией не редактируется");
            Note(layer, log);
            ((ILayers)map.Layers).EditLayer = layer;
            int keysBefore = ((IElementKeys)layer.ElementKeys).Count;
            int started = layer.StartEdit();
            int state = layer.EditState;
            log($"StartEdit={started} EditState={state}");
            if (started <= 0)
                throw new Mcp.ToolError("Слой не захвачен.");

            bool open = true;
            try
            {
                var result = action();
                int stopped = layer.StopEdit();
                open = false;
                log($"StopEdit={stopped} EditState={layer.EditState}");
                return result;
            }
            catch (Exception ex)
            {
                try { ((IMapDoc)map).Undo(); } catch { /* второй Undo не вызываем */ }
                if (open)
                {
                    try { layer.StopEdit(); } catch { /* слой уже отпущен */ }
                }
                int keysAfter = ((IElementKeys)layer.ElementKeys).Count;
                bool keyOk = keepSys == 0 || Element(layer, keepSys) != null;
                log($"после Undo ключей {keysBefore} -> {keysAfter}, объект {keepSys} {(keyOk ? "на месте" : "пропал")}");
                if (keysAfter != keysBefore || !keyOk)
                {
                    log("Undo не собрал слой");
                    throw new Mcp.ToolError("Undo не собрал слой.");
                }
                if (ex is Mcp.ToolError)
                    throw;
                throw new Mcp.ToolError("Сбой команды.");
            }
        }
    }
}
