namespace MatBi.Core.Configuration;

/// <summary>Where MatBi keeps its files. Set by the data folder of the app.</summary>
public class MatBiOptions
{
    /// <summary>The uploaded CSV and Excel files.</summary>
    public string FilesPath { get; set; } = "/data/files";
}
