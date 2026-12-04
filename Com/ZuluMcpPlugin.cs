using System.Runtime.InteropServices;

namespace ZuluMcp.Com;

// Руководство задаёт ConnectZuluPlugin как метод IDispatch:
// HRESULT ConnectZuluPlugin([in] IDispatch* pConn, [out,retval] VARIANT_BOOL* pRetVal).
// Zulu создаёт объект через CoCreateInstance(..., IID_IDispatch). У comhost .NET
// такой запрос возвращает E_NOINTERFACE, если у класса нет явного дуального
// интерфейса и отдельной реализации IDispatch. CLSID класса при этом тот же.
[ComImport]
[Guid("C3B7E8A1-4F62-4D19-9A70-6E2F1B8C5D34")]
[InterfaceType(ComInterfaceType.InterfaceIsDual)]
public interface IZuluMcpPlugin
{
    [DispId(1)]
    [return: MarshalAs(UnmanagedType.VariantBool)]
    bool ConnectZuluPlugin([MarshalAs(UnmanagedType.IDispatch)] object connector);

    [DispId(2)]
    void DisconnectZuluPlugin();

    [DispId(3)]
    [return: MarshalAs(UnmanagedType.VariantBool)]
    bool Ping();
}

[ComVisible(true)]
[Guid("A7C3E1B4-5D28-4F0A-9C61-2B8E4D6F0A13")]
[ProgId("ZuluMcp.Plugin")]
[ClassInterface(ClassInterfaceType.None)]
public sealed class ZuluMcpPlugin : IZuluMcpPlugin, ZuluMcpPlugin.ComDispatch
{
    // Пустая реализация с IID IDispatch. Без неё CoCreateInstance(IID_IDispatch) даёт 0x80004002.
    [ComImport]
    [Guid("00020400-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ComDispatch
    {
    }

    static readonly object Gate = new();
    static PluginHost? _host;

    public bool ConnectZuluPlugin(object connector)
    {
        var link = (Zulu.IPluginConnector)connector;
        lock (Gate)
        {
            _host ??= PluginHost.StartOnThisThread(link.Zulu);
            link.Lock();
        }
        return true;
    }

    public void DisconnectZuluPlugin()
    {
        lock (Gate)
        {
            _host?.Stop();
            _host = null;
        }
    }

    public bool Ping()
    {
        lock (Gate)
        {
            if (_host == null)
                return false;
            _host.Report();
            return true;
        }
    }
}
