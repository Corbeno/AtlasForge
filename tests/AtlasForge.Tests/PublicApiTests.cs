using System.Reflection;

namespace AtlasForge.Tests;

public class PublicApiTests
{
    static IEnumerable<string> Signatures()
    {
        const BindingFlags flags =
            BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.Instance
            | BindingFlags.Static
            | BindingFlags.NonPublic;
        foreach (
            var assembly in new[]
            {
                typeof(Document).Assembly,
                typeof(Mesh).Assembly,
                typeof(PluginBuilder).Assembly,
                typeof(SelectionEdit).Assembly,
            }
        )
        foreach (var type in assembly.GetExportedTypes())
        {
            var name = assembly.GetName().Name + " " + type.FullName;
            yield return $"{name} : {type.BaseType} {type.Attributes} {string.Join(",", type.GetInterfaces().Select(i => i.ToString()).Order(StringComparer.Ordinal))}";
            foreach (var member in type.GetMembers(flags))
            {
                if (member is MethodBase m && (m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly))
                {
                    var args = string.Join(
                        ",",
                        m.GetParameters()
                            .Select(p =>
                                p.Name
                                + (
                                    p.IsOptional
                                        ? "="
                                            + (
                                                p.DefaultValue is { } v
                                                    ? Convert.ToString(
                                                        v,
                                                        System.Globalization.CultureInfo.InvariantCulture
                                                    )
                                                    : "null"
                                            )
                                        : ""
                                )
                            )
                    );
                    yield return $"{name} {m.Attributes} {m} ({args})";
                }
                if (member is FieldInfo f && (f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly))
                    yield return $"{name} {f.Attributes} {f}"
                        + (
                            f.IsLiteral
                                ? "="
                                    + Convert.ToString(
                                        f.GetRawConstantValue(),
                                        System.Globalization.CultureInfo.InvariantCulture
                                    )
                                : ""
                        );
            }
        }
    }

    [Fact]
    public void PublicSdkMatchesReviewedSurface()
    {
        var actual = Signatures().Select(line => line.TrimEnd()).Order(StringComparer.Ordinal).ToArray();
        var path = Path.Combine(AppContext.BaseDirectory, "PublicApi.txt");
        if (Environment.GetEnvironmentVariable("ATLASFORGE_WRITE_API") is { Length: > 0 } output)
        {
            File.WriteAllLines(output, actual);
            return;
        }
        var expected = File.ReadAllLines(path);
        Assert.Empty(expected.Except(actual));
        Assert.Empty(actual.Except(expected));
    }
}
