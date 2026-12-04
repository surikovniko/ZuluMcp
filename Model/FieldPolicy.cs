using Zb;

namespace ZuluMcp.Model;

static class FieldPolicy
{
    static readonly Dictionary<string, string[]> Allow = new(StringComparer.Ordinal)
    {
        ["Источник"] = new[] { "Name", "T1_r", "Tnv_r", "H_ras", "H_geo", "TGraph" },
        ["Узел"] = new[] { "Name", "H_geo" },
        ["Потребитель"] = new[] { "Adres", "Name", "N_schem", "Qo_r", "Qsv_r", "Qgv_sred", "T1_r", "T3_r", "T2_r", "Tvso_r", "Hso_r" },
        ["Задвижка"] = new[] { "Name", "Mark_pod", "Mark_obr", "Dpod", "Dobr", "Per_pod", "Per_obr", "H_geo" },
        ["Участки"] = new[] { "L", "Dpod", "Dobr", "Ke_pod", "Ke_obr", "Kz_pod", "Kz_obr", "Ke_con_pod", "Ke_con_obr" },
    };

    public static bool IsWritable(string typeName, string field, IZbFieldInfo info) =>
        Allow.TryGetValue(typeName, out var allowed)
        && allowed.Contains(field)
        && !info.ReadOnly;

    public static void Validate(string typeName, IReadOnlyDictionary<string, object?> fields, IZbDataset sample)
    {
        if (!Allow.TryGetValue(typeName, out var allowed))
            throw new Mcp.ToolError("Для этого типа запись в первой версии не открыта.");

        foreach (var (name, value) in fields)
        {
            if (!allowed.Contains(name))
                throw new Mcp.ToolError($"Поле {name} не записывается.");
            int index = Semantics.IndexOf(sample, name);
            if (index < 0)
                throw new Mcp.ToolError($"Нет поля {name}.");
            var info = sample.GetFieldInfo(index);
            if (info.ReadOnly)
                throw new Mcp.ToolError($"Поле {name} только для чтения.");
            CheckUnits(name, value);
            CheckBook(info, name, value);
        }
    }

    static void CheckUnits(string name, object? value)
    {
        if (name != "Dpod" && name != "Dobr")
            return;
        if (value is not double and not float and not decimal and not byte and not short and not int and not long)
            throw new Mcp.ToolError("Диаметр в метрах, например 0.1");
        double diameter = Convert.ToDouble(value);
        if (diameter <= 0 || diameter >= 2)
            throw new Mcp.ToolError("Диаметр в метрах, например 0.1");
    }

    static void CheckBook(IZbFieldInfo info, string name, object? value)
    {
        bool book = name == "N_schem";
        try
        {
            if (info.Book != null)
                book = true;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }

        if (!book && !IsIntegerColumn(info.Type))
            return;
        if (value is byte or short or int or long)
            return;
        if (book)
            throw new Mcp.ToolError($"Поле {name} принимает целочисленный ключ справочника, не подпись.");
        throw new Mcp.ToolError($"Поле {name} принимает число, не текст.");
    }

    static bool IsIntegerColumn(zbFieldType type) => type is
        zbFieldType.zbftSmallint or zbFieldType.zbftInteger or zbFieldType.zbftWord
        or zbFieldType.zbftAutoInc or zbFieldType.zbftLargeint or zbFieldType.zbftShortint
        or zbFieldType.zbftByte or zbFieldType.zbftLongWord or zbFieldType.zbftLargeWord;
}
