using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ZuluMcp.Mcp;

sealed class McpHost
{
    static readonly HashSet<string> ProtocolVersions = new(StringComparer.Ordinal)
    {
        "2025-03-26",
        "2025-06-18",
    };

    readonly HttpListener _listener = new();
    readonly Com.StaQueue _sta;
    readonly ToolRegistry _tools;
    readonly Action<string> _log;
    readonly SemaphoreSlim _call = new(1, 1);
    readonly string _session = Guid.NewGuid().ToString("N");

    public McpHost(Com.StaQueue sta, ToolRegistry tools, Action<string> log)
    {
        _sta = sta;
        _tools = tools;
        _log = log;
        if (_sta.Handle == IntPtr.Zero)
            throw new InvalidOperationException("Окно очереди главного потока не создано.");
        _listener.Prefixes.Add("http://127.0.0.1:8765/");
    }

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(Loop);
    }

    public void Stop()
    {
        try
        {
            if (_listener.IsListening)
                _listener.Stop();
            _listener.Close();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    async Task Loop()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync();
            }
            catch (Exception)
            {
                if (!_listener.IsListening)
                    break;
                continue;
            }

            _ = Task.Run(() => Serve(ctx));
        }
    }

    void Serve(HttpListenerContext ctx)
    {
        try
        {
            using (ctx.Response)
            {
                if (!IsLoopback(ctx.Request))
                {
                    ctx.Response.Abort();
                    return;
                }

                string path = ctx.Request.Url?.AbsolutePath ?? "";
                if (!path.Equals("/mcp", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Response.StatusCode = 404;
                    return;
                }

                if (ctx.Request.HttpMethod is "GET" or "DELETE")
                {
                    ctx.Response.StatusCode = 405;
                    ctx.Response.Headers["Allow"] = "POST";
                    return;
                }

                if (!ctx.Request.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Response.StatusCode = 405;
                    ctx.Response.Headers["Allow"] = "POST";
                    return;
                }

                if (!OriginAllowed(ctx.Request))
                {
                    ctx.Response.StatusCode = 403;
                    return;
                }

                string? accept = ctx.Request.Headers["Accept"];
                if (accept == null || accept.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    ctx.Response.StatusCode = 406;
                    return;
                }

                JsonNode? message = ReadJson(ctx.Request, out string? parseError);
                if (parseError != null || message is not JsonObject request)
                {
                    WriteJson(ctx.Response, Error(NullId(), -32700, parseError ?? "Тело не JSON."));
                    return;
                }

                if (!IsRpc(request) || request["method"] is not JsonValue methodValue
                    || !methodValue.TryGetValue<string>(out string? method) || string.IsNullOrEmpty(method))
                {
                    WriteJson(ctx.Response, Error(CopyId(request), -32600, "Нет jsonrpc 2.0 или метода."));
                    return;
                }

                if (IsNotification(request))
                {
                    if (!SessionMatches(ctx.Request))
                    {
                        ctx.Response.StatusCode = 404;
                        return;
                    }

                    ctx.Response.StatusCode = 202;
                    ctx.Response.ContentLength64 = 0;
                    ctx.Response.Headers["Mcp-Session-Id"] = _session;
                    return;
                }

                if (!method.Equals("initialize", StringComparison.Ordinal) && !SessionMatches(ctx.Request))
                {
                    ctx.Response.StatusCode = 404;
                    return;
                }

                WriteJson(ctx.Response, Dispatch(request, method, ctx.Request.Headers["MCP-Protocol-Version"]));
            }
        }
        catch (Exception ex)
        {
            TryLog(ex.ToString());
            try
            {
                ctx.Response.StatusCode = 500;
                ctx.Response.Close();
            }
            catch (Exception)
            {
            }
        }
    }

    JsonObject Dispatch(JsonObject request, string method, string? protocolHeader)
    {
        JsonNode? id = CopyId(request);
        try
        {
            JsonNode result = method switch
            {
                "initialize" => Initialize(request, protocolHeader),
                "ping" => new JsonObject(),
                "tools/list" => ListTools(),
                "tools/call" => CallTool(request),
                _ => throw new RpcException(-32601, "Метод не поддерживается."),
            };
            return new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["result"] = result,
            };
        }
        catch (RpcException ex)
        {
            return Error(id, ex.Code, ex.Message);
        }
    }

    JsonObject Initialize(JsonObject request, string? protocolHeader)
    {
        string offered = protocolHeader ?? "2025-03-26";
        if (request["params"] is JsonObject pars
            && pars["protocolVersion"] is JsonValue version
            && version.TryGetValue<string>(out string? text)
            && !string.IsNullOrEmpty(text))
        {
            offered = text;
        }

        if (!ProtocolVersions.Contains(offered))
            offered = "2025-03-26";

        return new JsonObject
        {
            ["protocolVersion"] = offered,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject { ["listChanged"] = false },
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "zulu-mcp",
                ["version"] = "0.1.0",
            },
        };
    }

    JsonObject ListTools()
    {
        var tools = new JsonArray();
        foreach (var tool in _tools.All)
        {
            tools.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = tool.Schema.DeepClone(),
            });
        }
        return new JsonObject { ["tools"] = tools };
    }

    JsonObject CallTool(JsonObject request)
    {
        if (request["params"] is not JsonObject pars
            || pars["name"] is not JsonValue nameValue
            || !nameValue.TryGetValue<string>(out string? name)
            || string.IsNullOrEmpty(name))
        {
            throw new RpcException(-32602, "У tools/call нет name.");
        }

        var tool = _tools.Find(name);
        JsonElement arguments = default;
        if (pars["arguments"] is JsonNode argsNode)
        {
            using var parsed = JsonDocument.Parse(argsNode.ToJsonString());
            arguments = parsed.RootElement.Clone();
        }

        if (tool == null)
            return ToolBody("Нет команды " + name + ".", true);

        _call.Wait();
        try
        {
            JsonNode payload;
            try
            {
                payload = _sta.Invoke(() => tool.Execute(arguments));
            }
            catch (ToolError ex)
            {
                TryLog(name + ": " + ex.Message);
                return ToolBody(ex.Message, true);
            }
            catch (Exception ex)
            {
                TryLog(name + Environment.NewLine + ex);
                return ToolBody("Сбой команды.", true);
            }

            return ToolBody(payload.ToJsonString(), false);
        }
        finally
        {
            _call.Release();
        }
    }

    static JsonObject ToolBody(string text, bool isError) => new()
    {
        ["content"] = new JsonArray
        {
            new JsonObject { ["type"] = "text", ["text"] = text },
        },
        ["isError"] = isError,
    };

    void TryLog(string line)
    {
        try
        {
            _sta.Invoke(() =>
            {
                _log(line);
                return 0;
            });
        }
        catch (Exception)
        {
        }
    }

    static bool IsLoopback(HttpListenerRequest request)
    {
        var address = request.RemoteEndPoint?.Address;
        if (address == null)
            return false;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        return address.Equals(IPAddress.Loopback);
    }

    static bool OriginAllowed(HttpListenerRequest request)
    {
        string? origin = request.Headers["Origin"];
        if (string.IsNullOrEmpty(origin))
            return true;
        return origin.Equals("http://127.0.0.1:8765", StringComparison.OrdinalIgnoreCase)
            || origin.Equals("http://localhost:8765", StringComparison.OrdinalIgnoreCase);
    }

    bool SessionMatches(HttpListenerRequest request)
    {
        string? sent = request.Headers["Mcp-Session-Id"];
        return string.Equals(sent, _session, StringComparison.Ordinal);
    }

    static JsonNode? ReadJson(HttpListenerRequest request, out string? error)
    {
        error = null;
        try
        {
            using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
            string body = reader.ReadToEnd();
            if (string.IsNullOrWhiteSpace(body))
            {
                error = "Тело не JSON.";
                return null;
            }
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            error = "Тело не JSON.";
            return null;
        }
    }

    static bool IsRpc(JsonObject request) =>
        request["jsonrpc"] is JsonValue version
        && version.TryGetValue<string>(out string? text)
        && text == "2.0";

    static bool IsNotification(JsonObject request) =>
        !request.ContainsKey("id") || request["id"] is null;

    static JsonNode CopyId(JsonObject request) =>
        request["id"]?.DeepClone() ?? NullId();

    static JsonNode NullId() => JsonNode.Parse("null")!;

    static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id ?? NullId(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    };

    void WriteJson(HttpListenerResponse response, JsonObject payload)
    {
        var bytes = Encoding.UTF8.GetBytes(payload.ToJsonString());
        response.StatusCode = 200;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        response.Headers["Mcp-Session-Id"] = _session;
        response.OutputStream.Write(bytes, 0, bytes.Length);
    }

    sealed class RpcException : Exception
    {
        public RpcException(int code, string message) : base(message) => Code = code;
        public int Code { get; }
    }
}
