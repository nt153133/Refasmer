using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace JetBrains.Refasmer;

public partial class MetadataImporter
{
    private StringHandle ImportValue( StringHandle src ) => _builder.GetOrAddString(_reader.GetString(src));

    private GuidHandle ImportValue( GuidHandle src )
    {
        // MetadataReader.GetGuid only guards the nil handle; an index past the end of the #GUID heap reads out of
        // bounds and throws BadImageFormatException. Obfuscators and assembly mergers do emit such indexes - the
        // EncBaseId column in particular, which is EnC bookkeeping and carries no meaning outside a delta. Drop the
        // value rather than fail the whole import.
        if (src.IsNil)
            return default;

        var index = MetadataTokens.GetHeapOffset(src);
        if (index <= 0 || (long)index * GuidSize > _reader.GetHeapSize(HeapIndex.Guid))
        {
            Warning?.Invoke($"Guid index {index} is outside the #GUID heap, importing an empty value instead");
            return default;
        }

        return _builder.GetOrAddGuid(_reader.GetGuid(src));
    }

    private const int GuidSize = 16;

    private BlobHandle ImportValue( BlobHandle src ) => _builder.GetOrAddBlob(_reader.GetBlobContent(src));
}
