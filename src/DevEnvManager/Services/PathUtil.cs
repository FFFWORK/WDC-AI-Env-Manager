namespace DevEnvManager.Services;

public static class PathUtil
{
    public static bool TryNormalizeRoot(string? input, out string normalized, out string error)
    {
        normalized = string.Empty;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            error = "目录不能为空。";
            return false;
        }

        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(input.Trim().Trim('"'));
            if (!Path.IsPathFullyQualified(expanded))
            {
                error = "请输入完整的本地路径，例如 D:\\AI\\Tools。";
                return false;
            }

            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded));
            if (full.StartsWith(@"\\", StringComparison.Ordinal))
            {
                error = "不支持网络路径，请选择本地磁盘目录。";
                return false;
            }

            var root = Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full) ?? string.Empty);
            if (string.IsNullOrWhiteSpace(root) ||
                !Directory.Exists(root))
            {
                error = "目标磁盘不存在。";
                return false;
            }

            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
            {
                error = "请选择磁盘下的子目录，不要直接使用磁盘根目录。";
                return false;
            }

            normalized = full;
            return true;
        }
        catch (Exception ex)
        {
            error = $"路径无效：{ex.Message}";
            return false;
        }
    }
}
