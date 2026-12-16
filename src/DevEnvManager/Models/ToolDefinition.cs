namespace DevEnvManager.Models;

public enum ToolOrigin
{
    Wdc,
    Custom,
}

public sealed record ToolDefinition(
    string Id,
    string Name,
    string Description,
    string IconText,
    string IconColorHex,
    string CategoryKey,
    string CategoryLabel,
    ToolOrigin Origin,
    string? WingetId,
    string? MigrationGroup,
    string? WdcFlowId,
    string? WdcWrapperArguments = null,
    bool RequiresElevation = true)
{
    public bool IsCustom => Origin == ToolOrigin.Custom;

    public string? WdcSetupUrl => string.IsNullOrWhiteSpace(WdcFlowId)
        ? null
        : $"https://aka.ms/devconfig/{WdcFlowId}/setup.ps1";

    public string SourceLabel => Origin == ToolOrigin.Wdc
        ? "Windows Dev Config"
        : "自定义工具";
}
