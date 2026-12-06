using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZuluMcp.Mcp;

sealed class Tool
{
    public Tool(string name, string description, string schema, Func<JsonElement, JsonNode> execute)
    {
        Name = name;
        Description = description;
        Schema = JsonNode.Parse(schema) ?? new JsonObject();
        Execute = execute;
    }

    public string Name { get; }
    public string Description { get; }
    public JsonNode Schema { get; }
    public Func<JsonElement, JsonNode> Execute { get; }
}

sealed class ToolRegistry
{
    readonly Dictionary<string, Tool> _tools;

    ToolRegistry(Dictionary<string, Tool> tools) => _tools = tools;

    public IReadOnlyCollection<Tool> All => _tools.Values;

    public Tool? Find(string name) => _tools.TryGetValue(name, out var tool) ? tool : null;

    public static ToolRegistry Create(Zulu.IZulu zulu, Action<string> log)
    {
        var tools = new Dictionary<string, Tool>(StringComparer.Ordinal);
        Add(tools, new Tool(
            "zulu_status",
            "Имя открытой карты, тепловой слой, ключи его типов и версия Zulu.",
            """{"type":"object","properties":{"layer":{"type":"string"}},"additionalProperties":false}""",
            args => Model.HeatLayer.Status(zulu, args, log)));
        Add(tools, new Tool(
            "zulu_list_objects",
            "Объекты теплового слоя: Sys, тип, режим и имя. typeId можно не передавать.",
            """
            {"type":"object","properties":{"typeId":{"type":"integer"},"layer":{"type":"string"}},"additionalProperties":false}
            """,
            args => Model.ObjectCatalog.List(zulu, args)));
        Add(tools, new Tool(
            "zulu_get_object",
            "Карточка одного объекта теплового слоя по Sys.",
            """
            {"type":"object","properties":{"sys":{"type":"integer"}},"required":["sys"],"additionalProperties":false}
            """,
            args => Model.ObjectCatalog.Get(zulu, args)));
        Add(tools, new Tool(
            "zulu_get_geo",
            "Широта и долгота объекта по Sys, в градусах. " +
            "Точка GetXY переводится системой координат слоя. " +
            "lat — широта, lon — долгота. " +
            "У участка в ответе каждая вершина.",
            """
            {"type":"object","properties":{"sys":{"type":"integer"},"layer":{"type":"string"}},"required":["sys"],"additionalProperties":false}
            """,
            args => Model.ObjectCatalog.GetGeo(zulu, args)));
        Add(tools, new Tool(
            "zulu_set_fields",
            "Записать исходные поля одного объекта открытого теплового слоя по Sys. " +
            "Диаметры Dpod и Dobr — внутренние, в метрах (0.1, не 100). " +
            "Шероховатость Ke_* — в миллиметрах. " +
            "N_schem — целочисленный ключ справочника, не подпись. " +
            "Результаты расчёта команда не принимает.",
            """
            {"type":"object","properties":{"sys":{"type":"integer"},"layer":{"type":"string"},"fields":{"type":"object","additionalProperties":true}},"required":["sys","fields"],"additionalProperties":false}
            """,
            args => Model.ObjectCatalog.SetFields(zulu, args)));
        Add(tools, new Tool(
            "zulu_add_section",
            "Новый участок между двумя уже стоящими узлами. " +
            "Координаты берутся из узлов, в системе GetXY. " +
            "Диаметры в fields — внутренние, в метрах. Шероховатость Ke_* — в миллиметрах.",
            """
            {"type":"object","properties":{"fromSys":{"type":"integer"},"toSys":{"type":"integer"},"mode":{"type":"string"},"layer":{"type":"string"},"fields":{"type":"object","additionalProperties":true}},"required":["fromSys","toSys"],"additionalProperties":false}
            """,
            args => Model.Geometry.AddSection(zulu, args, log)));
        Add(tools, new Tool(
            "zulu_insert_node",
            "Врезка узла в существующий участок. x и y — в системе координат GetXY.",
            """
            {"type":"object","properties":{"sectionSys":{"type":"integer"},"x":{"type":"number"},"y":{"type":"number"},"typeId":{"type":"integer"},"mode":{"type":"string"},"layer":{"type":"string"},"fields":{"type":"object","additionalProperties":true}},"required":["sectionSys","x","y","typeId"],"additionalProperties":false}
            """,
            args => Model.Geometry.InsertNode(zulu, args, log)));
        Add(tools, new Tool(
            "zulu_add_symbol",
            "Новая камера, потребитель или задвижка. x и y — в системе координат GetXY. Источник и участок этой командой не создаются.",
            """
            {"type":"object","properties":{"typeId":{"type":"integer"},"x":{"type":"number"},"y":{"type":"number"},"mode":{"type":"string"},"layer":{"type":"string"},"fields":{"type":"object","additionalProperties":true}},"required":["typeId","x","y"],"additionalProperties":false}
            """,
            args => Model.Geometry.AddSymbol(zulu, args, log)));
        Add(tools, new Tool(
            "zulu_move_node",
            "Перенос узла, потребителя или задвижки. x и y — новая точка в системе координат GetXY.",
            """
            {"type":"object","properties":{"sys":{"type":"integer"},"x":{"type":"number"},"y":{"type":"number"},"layer":{"type":"string"}},"required":["sys","x","y"],"additionalProperties":false}
            """,
            args => Model.Geometry.MoveNode(zulu, args, log)));
        Add(tools, new Tool(
            "zulu_delete_object",
            "Удаление объекта теплового слоя по Sys.",
            """
            {"type":"object","properties":{"sys":{"type":"integer"}},"required":["sys"],"additionalProperties":false}
            """,
            args => Model.Geometry.DeleteObject(zulu, args, log)));
        Add(tools, new Tool(
            "zulu_delete_record",
            "Удаление строки семантики открытого теплового слоя по Sys и typeId. " +
            "Объект на карте не снимает. " +
            "typeId — ключ типа слоя: Sys уникален только внутри таблицы этого типа.",
            """
            {"type":"object","properties":{"sys":{"type":"integer"},"typeId":{"type":"integer"},"layer":{"type":"string"}},"required":["sys","typeId"],"additionalProperties":false}
            """,
            args => Model.ObjectCatalog.DeleteRecord(zulu, args, log)));
        Add(tools, new Tool(
            "zulu_list_labels",
            "Варианты надписей теплового слоя: имя, поля, масштаб 1:1 и ограничение роста. " +
            "mapScale — масштаб текущего окна.",
            """{"type":"object","properties":{},"additionalProperties":false}""",
            _ => Model.Labels.List(zulu)));
        Add(tools, new Tool(
            "zulu_get_label",
            "Один вариант надписей по id из zulu_list_labels. " +
            "Если передан sys, в ответе положение бирки этого объекта.",
            """
            {"type":"object","properties":{"id":{"type":"integer"},"sys":{"type":"integer"}},"required":["id"],"additionalProperties":false}
            """,
            args => Model.Labels.Get(zulu, args)));
        Add(tools, new Tool(
            "zulu_set_label",
            "Масштаб и видимость варианта надписей. basicScale — масштаб 1:1, с которого бирка уменьшается при отдалении карты. " +
            "scaleLimited — не увеличивать бирку больше размера 1:1. " +
            "minScale и maxScale — диапазон показа; null снимает границу.",
            """
            {"type":"object","properties":{"id":{"type":"integer"},"basicScale":{"type":"number"},"scaleLimited":{"type":"boolean"},"enable":{"type":"boolean"},"minScale":{"type":["number","null"]},"maxScale":{"type":["number","null"]}},"required":["id"],"additionalProperties":false}
            """,
            args => Model.Labels.Set(zulu, args, log)));
        Add(tools, new Tool(
            "zulu_move_label",
            "Сдвиг бирки одного объекта. dx и dy — в единицах snapX и snapY из zulu_get_label, не в пикселях. На этом слое это GetXY, умноженный на 100.",
            """
            {"type":"object","properties":{"id":{"type":"integer"},"sys":{"type":"integer"},"dx":{"type":"number"},"dy":{"type":"number"}},"required":["id","sys","dx","dy"],"additionalProperties":false}
            """,
            args => Model.Labels.Move(zulu, args, log)));
        return new ToolRegistry(tools);
    }

    static void Add(Dictionary<string, Tool> tools, Tool tool) => tools.Add(tool.Name, tool);
}
