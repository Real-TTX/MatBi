using System.Globalization;

namespace MatBi.Tests.Support;

/// <summary>For a while the texts come in this language.</summary>
internal sealed class Speaking : IDisposable
{
    private readonly CultureInfo _before = CultureInfo.CurrentUICulture;

    public Speaking(string language)
    {
        TextCatalog.Add(typeof(Program).Assembly);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
    }

    public void Dispose() => CultureInfo.CurrentUICulture = _before;
}
