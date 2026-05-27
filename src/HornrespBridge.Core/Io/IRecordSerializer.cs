using HornrespBridge.Core.Model;

namespace HornrespBridge.Core.Io;

/// <summary>Serializes a <see cref="HornrespRecord"/> to the text form Hornresp consumes on import.</summary>
public interface IRecordSerializer
{
    /// <summary>The file extension (including dot) Hornresp expects for this format, e.g. ".txt".</summary>
    string FileExtension { get; }

    string ToImportText(HornrespRecord record);

    /// <summary>Write <paramref name="record"/> to <paramref name="path"/> using this serializer.</summary>
    void WriteFile(HornrespRecord record, string path);
}
