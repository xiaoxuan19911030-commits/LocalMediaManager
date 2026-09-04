using System.Reflection;
namespace LocalMediaManager.Bridge;
internal static class ProductVersion
{
    public static string Current => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "unknown";
}
