using System.Text;

namespace FB2Writer.Services;

/// <summary>
/// Вспомогательный класс, содержащий методы расширения для коллекций.
/// </summary>
public static class EnumerableExtensions
{
    /// <summary>
    /// Преобразует перечисляемую последовательность в список или возвращает null, если последовательность пуста или равна null.
    /// </summary>
    /// <typeparam name="T">Тип элементов в последовательности.</typeparam>
    /// <param name="source">Исходная перечисляемая последовательность.</param>
    /// <returns>Список элементов или null, если последовательность пуста или равна null.</returns>
    public static List<T>? ToListOrNull<T>(this IEnumerable<T>? source) // Добавлен ?
    {
        if (source == null) return null;

        var list = source.ToList();
        return list.Count > 0 ? list : null;
    }
}