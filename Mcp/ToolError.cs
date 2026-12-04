namespace ZuluMcp.Mcp;

sealed class ToolError : Exception
{
    public ToolError(string message) : base(message) { }
}
