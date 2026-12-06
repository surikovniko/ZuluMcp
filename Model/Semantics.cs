using System.Globalization;
using System.Runtime.InteropServices;
using Zb;
using ZuluLib;

namespace ZuluMcp.Model;

sealed class Semantics
{
    // zbKeyOptions.zbkoStrings: ключи в одной строке, разделитель — перевод строки.
    // Число 1 сюда подставлять нельзя: это zbkoBinaryFile, Zulu ищет файл, а не ключ.
    const int ZbkoStrings = 2;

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
            if (!requireRow || probeSys == 0 || semantics.RowExists(probeSys))
                return semantics;
        }

        var info = ((IBases)layer.Bases).get_ItemById(baseId);
        return new Semantics(info.Open());
    }

    public IZbDataset? Read(int sys)
    {
        var ds = _db.SelectByKey(sys);
        if (ds == null || ds.Eof)
        {
            Release(ds);
            return null;
        }
        return ds;
    }

    public bool RowExists(int sys)
    {
        var ds = Read(sys);
        Release(ds);
        return ds != null;
    }

    public static void Release(object? com)
    {
        if (com == null)
            return;
        try
        {
            while (Marshal.ReleaseComObject(com) > 0)
            {
            }
        }
        catch (COMException)
        {
        }
        catch (InvalidComObjectException)
        {
        }
    }

    public object? Value(IZbDataset ds, string field)
    {
        int index = IndexOf(ds, field);
        return index < 0 ? null : Unwrap(ds.GetFieldValueVar(index));
    }

    public string Display(IZbDataset ds, int index) => ds.get_FieldDisplayValue(index) ?? "";

    public void Delete(int sys)
    {
        if (!RowExists(sys))
            throw new Mcp.ToolError($"Нет записи Sys {sys}.");

        bool ok;
        try
        {
            // Key и поле Sys вместе: пустые Fields в справке — дополнительные условия,
            // а не «удалить всё». Оба аргумента держат удаление на одной строке.
            ok = _db.DeleteBaseRecord(sys, "Sys", sys);
        }
        catch (COMException ex)
        {
            string detail = _db.LastErrorString ?? "";
            throw new Mcp.ToolError(string.IsNullOrWhiteSpace(detail) ? ex.Message : detail.Trim());
        }

        if (!ok)
            throw new Mcp.ToolError(string.IsNullOrWhiteSpace(_db.LastErrorString)
                ? "Запись не удалена."
                : _db.LastErrorString.Trim());

        try { _db.Refresh(); }
        catch (COMException) { }

        if (RowExists(sys))
            throw new Mcp.ToolError("Удаление прошло, запись ещё читается.");
    }

    public void EnsureBlank(int sys)
    {
        if (RowExists(sys))
            return;

        for (int attempt = 0; attempt < 2; attempt++)
        {
            _db.AppendBlankByKeySet(sys.ToString(CultureInfo.InvariantCulture), ZbkoStrings);
            if (RowExists(sys))
                return;
            if (attempt == 0)
            {
                try { _db.Refresh(); }
                catch (COMException) { }
            }
        }

        string detail = _db.LastErrorString ?? "";
        throw new Mcp.ToolError(string.IsNullOrWhiteSpace(detail)
            ? "Семантика нового объекта не создана."
            : "Семантика нового объекта не создана. " + detail.Trim());
    }

    public IReadOnlyDictionary<string, object?> Write(
        int sys, string typeName, IReadOnlyDictionary<string, object?> fields)
    {
        IZbDataset? before = Read(sys) ?? throw new Mcp.ToolError("Семантика не создана.");
        try
        {
            FieldPolicy.Validate(typeName, fields, before);

            var names = fields.Keys.ToArray();
            var values = names.Select(n => fields[n] ?? DBNull.Value).ToArray();
            bool ok = _db.UpdateBaseRecord(sys, names, values, names.Length);
            if (!ok)
                throw new Mcp.ToolError(string.IsNullOrWhiteSpace(_db.LastErrorString)
                    ? "Запись полей не прошла."
                    : _db.LastErrorString);

            Release(before);
            before = null;

            var after = Read(sys) ?? throw new Mcp.ToolError("Запись прошла, запись объекта не читается.");
            try
            {
                var echo = new Dictionary<string, object?>();
                foreach (var name in names)
                    echo[name] = Value(after, name);
                return echo;
            }
            finally
            {
                Release(after);
            }
        }
        finally
        {
            Release(before);
        }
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
