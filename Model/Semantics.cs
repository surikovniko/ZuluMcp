using System.Runtime.InteropServices;
using Zb;
using ZuluLib;

namespace ZuluMcp.Model;

sealed class Semantics
{
    readonly IZbDatabase _db;

    Semantics(IZbDatabase db) => _db = db;

    public static Semantics Open(Layer layer, int baseId, int probeSys, bool requireRow = true)
    {
        foreach (var query in new[] { "Основной", "" })
        {
            IZbDatabase? db = TryQuery(layer, baseId, query);
            if (db == null)
                continue;
            var semantics = new Semantics(db);
            if (!requireRow || probeSys == 0 || semantics.Read(probeSys) != null)
                return semantics;
        }

        var info = ((IBases)layer.Bases).get_ItemById(baseId);
        return new Semantics(info.Open());
    }

    public IZbDataset? Read(int sys)
    {
        var ds = _db.SelectByKey(sys);
        if (ds == null || ds.Eof)
            return null;
        return ds;
    }

    public object? Value(IZbDataset ds, string field)
    {
        int index = IndexOf(ds, field);
        return index < 0 ? null : Unwrap(ds.GetFieldValueVar(index));
    }

    public string Display(IZbDataset ds, int index) => ds.get_FieldDisplayValue(index) ?? "";

    public void EnsureBlank(int sys)
    {
        if (Read(sys) != null)
            return;
        object keys = new int[] { sys };
        if (!_db.AppendBlankByKeySet(keys, 1) || Read(sys) == null)
            throw new Mcp.ToolError("Семантика нового объекта не создана.");
    }

    public IReadOnlyDictionary<string, object?> Write(
        int sys, string typeName, IReadOnlyDictionary<string, object?> fields)
    {
        var before = Read(sys) ?? throw new Mcp.ToolError("Семантика не создана.");
        FieldPolicy.Validate(typeName, fields, before);

        var names = fields.Keys.ToArray();
        var values = names.Select(n => fields[n] ?? DBNull.Value).ToArray();
        bool ok = _db.UpdateBaseRecord(sys, names, values, names.Length);
        if (!ok)
            throw new Mcp.ToolError(string.IsNullOrWhiteSpace(_db.LastErrorString)
                ? "Запись полей не прошла."
                : _db.LastErrorString);

        var after = Read(sys) ?? throw new Mcp.ToolError("Запись прошла, запись объекта не читается.");
        var echo = new Dictionary<string, object?>();
        foreach (var name in names)
            echo[name] = Value(after, name);
        return echo;
    }

    public static int IndexOf(IZbDataset ds, string field)
    {
        for (int i = 0; i < ds.FieldCount; i++)
        {
            if (ds.GetFieldDef(i).Name == field)
                return i;
        }
        return -1;
    }

    public static object? Unwrap(object? value) =>
        value == null || value is DBNull ? null : value;

    static IZbDatabase? TryQuery(Layer layer, int baseId, string query)
    {
        try
        {
            return layer.OpenDatabase(baseId, query);
        }
        catch (COMException)
        {
            return null;
        }
    }
}
