using System.IO.Compression;
using System.Text.Json;

namespace FB2Writer.Services;

/// <summary>
/// Сервис для работы с файлами: открытие, выбор изображений и сохранение FB2-документов.
/// Интегрируется с Photino через <see cref="MessageHub"/> и использует <see cref="Fb2Service"/> и <see cref="EpubConverter"/>.
/// </summary>
public class FileService
{
    /// <summary>Максимальный допустимый размер изображения — 300 КБ.</summary>
    private const int MaxImageSizeBytes = 300 * 1024;

    /// <summary>
    /// Соответствие расширений файлов MIME-типам изображений.
    /// </summary>
    private static readonly Dictionary<string, string> ImageMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["jpg"] = "image/jpeg",
        ["jpeg"] = "image/jpeg",
        ["png"] = "image/png",
        ["gif"] = "image/gif",
        ["bmp"] = "image/bmp",
        ["webp"] = "image/webp",
        ["avif"] = "image/avif",
        ["svg"] = "image/svg+xml",
    };

    /// <summary>
    /// Асинхронно загружает FB2-файл по указанному пути и преобразует его в модель <see cref="Fb2BookExport"/>.
    /// Поддерживает как обычные .fb2, так и архивы .fb2.zip.
    /// </summary>
    /// <param name="filePath">Полный путь к файлу на диске.</param>
    /// <returns>Модель книги с метаданными, контентом и сносками.</returns>
    /// <exception cref="ArgumentException">Путь пуст или состоит из пробелов.</exception>
    /// <exception cref="FileNotFoundException">Файл по указанному пути не найден.</exception>
    /// <exception cref="InvalidOperationException">В ZIP-архиве отсутствует файл .fb2.</exception>
    public async Task<Fb2BookExport> LoadFileByPathAsync(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        await using var fs = new FileStream(
            filePath, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, useAsync: true);
        var store = new FB2ImageStore();
        var reader = new FB2InternalReader(store);

        if (!IsZipPath(filePath))
            return await Task.Run(() => reader.Read(fs, filePath)).ConfigureAwait(false);

        await using var archive = new ZipArchive(fs, ZipArchiveMode.Read);
        var entry = archive.Entries.FirstOrDefault(
                        e => e.FullName.EndsWith(".fb2", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("FB2-файл не найден в архиве.");

        await using var entryStream = entry.Open();
        return await Task.Run(() => reader.Read(entryStream, filePath)).ConfigureAwait(false);
    }

    /// <summary>
    /// Асинхронно читает файл изображения и преобразует его в Data URL (base64).
    /// Используется для подготовки изображений к вставке в редактор.
    /// </summary>
    /// <param name="localPath">Полный путь к файлу изображения на диске.</param>
    /// <returns>Строка вида data:image/png;base64,..., готовая к вставке в HTML/CSS.</returns>
    /// <exception cref="FileNotFoundException">Файл по указанному пути не найден.</exception>
    /// <exception cref="InvalidOperationException">Файл превышает допустимый размер.</exception>
    /// <exception cref="NotSupportedException">Расширение файла не соответствует поддерживаемому формату изображения.</exception>
    public static async Task<string> SelectImageAsync(string localPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);

        if (!File.Exists(localPath))
            throw new FileNotFoundException($"Файл не найден: «{localPath}».", localPath);

        // Проверяем размер до чтения, чтобы не грузить в память заведомо большой файл.
        EnsureImageSize(new FileInfo(localPath).Length);

        string ext = Path.GetExtension(localPath).TrimStart('.');
        if (!ImageMimeTypes.TryGetValue(ext, out string? mimeType))
            throw new NotSupportedException($"Неподдерживаемый формат изображения: «{Path.GetFileName(localPath)}».");

        byte[] imageBytes = await File.ReadAllBytesAsync(localPath).ConfigureAwait(false);
        EnsureImageSize(imageBytes.Length); // повторная проверка: файл мог измениться между вызовами

        return $"data:{mimeType};base64,{Convert.ToBase64String(imageBytes)}";
    }

    /// <summary>
    /// Асинхронно сохраняет JSON-представление документа в FB2-файл (или .fb2.zip).
    /// Использует временный файл для атомарности: при ошибке исходный файл не повреждается.
    /// </summary>
    /// <param name="jsonContent">JSON-элемент с данными редактора, подлежащий конвертации в FB2.</param>
    /// <param name="filePath">Полный путь к файлу, куда необходимо сохранить документ.</param>
    /// <exception cref="ArgumentException">Отсутствует содержимое документа.</exception>
    public async Task SaveFileAsync(JsonElement jsonContent, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        EnsureJsonContent(jsonContent);
        var store = new FB2ImageStore();
        var writer = new FB2InternalWriter(store);

        bool isZip = IsZipPath(filePath);
        string entryName = BuildEntryName(Path.GetFileName(filePath));

        await WriteAtomicallyAsync(filePath, stream =>
        {
            if (!isZip)
            {
                writer.Write(stream, jsonContent);
                return;
            }

            // leaveOpen: true — поток fs закрывает внешний метод после записи архива.
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            using var entryStream = archive.CreateEntry(entryName, CompressionLevel.Optimal).Open();
            writer.Write(entryStream, jsonContent);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Асинхронно экспортирует JSON-представление документа в EPUB-файл.
    /// Использует временный файл для атомарности: при ошибке целевой файл не повреждается.
    /// </summary>
    /// <param name="jsonContent">JSON-элемент с данными редактора, подлежащий конвертации в EPUB.</param>
    /// <param name="filePath">Полный путь к файлу, куда необходимо сохранить документ.</param>
    /// <exception cref="ArgumentException">Отсутствует содержимое документа.</exception>
    public async Task ExportEpubAsync(JsonElement jsonContent, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        EnsureJsonContent(jsonContent);

        var converter = new EpubConverter();
        await WriteAtomicallyAsync(filePath, stream => converter.ConvertJsonToEpub(stream, jsonContent))
            .ConfigureAwait(false);
    }

    #region Private helpers

    private static bool IsZipPath(string filePath) =>
        filePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    private static string BuildTempPath(string filePath) =>
        filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";

    private static string BuildEntryName(string fileName) =>
        fileName.EndsWith(".fb2.zip", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^4]
            : Path.GetFileNameWithoutExtension(fileName) + ".fb2";

    private static void EnsureJsonContent(JsonElement jsonContent)
    {
        if (jsonContent.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            throw new ArgumentException("Отсутствует содержимое документа для сохранения.", nameof(jsonContent));
    }

    private static void EnsureImageSize(long sizeBytes)
    {
        if (sizeBytes > MaxImageSizeBytes)
        {
            throw new InvalidOperationException(
                $"Файл изображения слишком большой ({sizeBytes / 1024.0:F1} КБ). " +
                $"Максимальный размер: {MaxImageSizeBytes / 1024} КБ.");
        }
    }

    /// <summary>
    /// Записывает данные во временный файл и атомарно заменяет им целевой файл.
    /// При любой ошибке временный файл удаляется, а исходный файл остаётся нетронутым.
    /// </summary>
    private static async Task WriteAtomicallyAsync(string filePath, Action<Stream> write)
    {
        string tempPath = BuildTempPath(filePath);

        try
        {
            await Task.Run(() =>
            {
                using var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                write(fs);
                fs.Flush(flushToDisk: true);
            }).ConfigureAwait(false);

            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            CleanTempFile(tempPath);
            throw;
        }
    }

    private static void CleanTempFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ошибки очистки не должны маскировать исходное исключение.
        }
    }

    #endregion
}