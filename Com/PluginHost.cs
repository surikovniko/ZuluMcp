namespace ZuluMcp.Com;

sealed class PluginHost
{
    public const string ListenUrl = "http://127.0.0.1:8765/mcp";

    readonly Zulu.IZulu _zulu;
    readonly StaQueue _sta;
    readonly Mcp.McpHost _mcp;
    readonly string? _listenError;

    PluginHost(Zulu.IZulu zulu, StaQueue sta, Mcp.McpHost mcp, string? listenError)
    {
        _zulu = zulu;
        _sta = sta;
        _mcp = mcp;
        _listenError = listenError;
    }

    public static PluginHost StartOnThisThread(Zulu.IZulu zulu)
    {
        var sta = new StaQueue();
        Action<string> log = line => TryPut(zulu, line);
        var tools = Mcp.ToolRegistry.Create(zulu, log);
        var mcp = new Mcp.McpHost(sta, tools, log);
        string? error = null;
        try
        {
            mcp.Start();
        }
        catch (Exception ex)
        {
            error = FormatListenError(ex);
            TryPut(zulu, error);
        }

        return new PluginHost(zulu, sta, mcp, error);
    }

    public void Report()
    {
        if (_listenError != null)
        {
            TryPut(_zulu, _listenError);
            return;
        }

        var channel = _zulu.OpenOutputChannel("ZuluMcp");
        channel.Title = "Zulu MCP";
        channel.PutLine("ZuluMcp слушает " + ListenUrl);
        channel.PutLine("Пароля нет: пока Zulu открыт, команду может вызвать любой локальный процесс.");
    }

    public void Stop()
    {
        _mcp.Stop();
        _sta.Close();
    }

    static string FormatListenError(Exception ex)
    {
        string user = Environment.UserDomainName + "\\" + Environment.UserName;
        return "ZuluMcp не занял http://127.0.0.1:8765/: " + ex
            + Environment.NewLine
            + "netsh http add urlacl url=http://127.0.0.1:8765/ user=" + user;
    }

    static void TryPut(Zulu.IZulu zulu, string line)
    {
        try
        {
            var channel = zulu.OpenOutputChannel("ZuluMcp");
            channel.Title = "Zulu MCP";
            channel.PutLine(line);
        }
        catch (Exception)
        {
        }
    }
}
