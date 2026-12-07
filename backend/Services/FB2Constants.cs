using System.Xml.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace FB2Writer.Services;
internal static class FB2Constants
{
    /// <summary>
    /// Пространство имён по умолчанию для FictionBook 2.0.
    /// </summary>
    internal static readonly XNamespace Ns = "http://www.gribuser.ru/xml/fictionbook/2.0";

    /// <summary>
    /// Пространство имён для XLink, используемое для ссылок на изображения.
    /// </summary>
    internal static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";

    /// <summary>
    /// Регистрирует провайдер кодовых страниц Windows до любого обращения к XML:
    /// FB2-документы часто объявлены в windows-1251, а XDocument.Load выбирает
    /// кодировку из декларации самостоятельно.
    /// </summary>
    internal static void RegisterEncodings() =>
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
}