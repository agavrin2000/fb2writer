using System.Reflection;
namespace FB2Writer;


/// <summary>
/// Предоставляет доступ к метаданным приложения, таким как имя сборки, отображаемое название и версия.
/// Данные извлекаются из атрибутов сборки, заданных в файле AssemblyInfo.cs или в CSPROJ.
/// </summary>
public static class AppInfo
{
    private static readonly Assembly _assembly = Assembly.GetExecutingAssembly();
   private static readonly AssemblyName _assemblyName = _assembly.GetName();

    /// <summary>
    /// Получает техническое имя сборки (например, "FB2Writer").
    /// Соответствует значению &lt;AssemblyName&gt; в CSPROJ-файле.
    /// Если имя не задано, возвращается значение по умолчанию "FB2 Writer".
    /// </summary>
     public static string AssemblyName { get; } = _assemblyName.Name ?? "FB2Writer";

    /// <summary>
    /// Получает пользовательское (дружелюбное) имя приложения, предназначенное для отображения в интерфейсе.
    /// Соответствует значению атрибута &lt;Product&gt; в CSPROJ-файле.
    /// Если атрибут не задан, возвращается значение <see cref="AssemblyName"/>.
    /// </summary>
   public static string FriendlyName { get; } =
        _assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? AssemblyName;


    /// <summary>
    /// Версия приложения.
    /// Извлекается из <see cref="AssemblyInformationalVersionAttribute"/> (поддерживает
    /// пре-релизные суффиксы, например «1.1.0-beta.2»). Build-метаданные после символа
    /// «+» (добавляемые SDK .NET 8+) отбрасываются.
    /// Если атрибут отсутствует, используется числовая версия сборки.
    /// </summary>
    public static string Version { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        string? informational = _assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            // SDK .NET 8+ добавляет «+&lt;commit&gt;» (SourceRevisionId) — скрываем от пользователя.
            int plusIndex = informational.IndexOf('+');
            return plusIndex >= 0 ? informational[..plusIndex] : informational;
        }

        // Фолбэк на AssemblyVersion — безопасно: определяем число компонентов динамически.
        Version? v = _assemblyName.Version;
        if (v is null) return "1.0.0";

        int fields = v.Build >= 0 ? 3 : v.Minor >= 0 ? 2 : 1;
        return v.ToString(fields);
    }
}
