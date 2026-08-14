using System;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace JetBrains.Refasmer;

public partial class MetadataImporter
{
    private int GetNextToken( TableIndex index ) => _builder.GetRowCount(index) + 1;

    private TypeDefinitionHandle NextTypeHandle() =>
        MetadataTokens.TypeDefinitionHandle(GetNextToken(TableIndex.TypeDef));

    private FieldDefinitionHandle NextFieldHandle() =>
        MetadataTokens.FieldDefinitionHandle(GetNextToken(TableIndex.Field));

    private MethodDefinitionHandle NextMethodHandle() =>
        MetadataTokens.MethodDefinitionHandle(GetNextToken(TableIndex.MethodDef));

    private ParameterHandle NextParameterHandle() => MetadataTokens.ParameterHandle(GetNextToken(TableIndex.Param));

    private EventDefinitionHandle NextEventHandle() =>
        MetadataTokens.EventDefinitionHandle(GetNextToken(TableIndex.Event));

    private PropertyDefinitionHandle NextPropertyHandle() =>
        MetadataTokens.PropertyDefinitionHandle(GetNextToken(TableIndex.Property));

    private static readonly Func<object, int?> RowId = MetaUtil.RowId;

    // A merged assembly can carry the same type under several resolution scopes - one per assembly that went into
    // the merge - so none of these lookups are single by construction. SingleOrDefault throws on such an input and
    // takes the whole import down with it; any of the duplicates is equally good for the purpose here.
    private EntityHandle FindMethod( string fullTypeName, string methodName, Func<BlobReader, bool> checkSignature )
    {
        var typeRefHandle = _reader.TypeReferences
            .FirstOrDefault(h => _reader.GetFullname(h) == fullTypeName);

        if (!IsNil(typeRefHandle))
        {
            return _reader.MemberReferences
                .Select(mrh => new { mrh, mr = _reader.GetMemberReference(mrh)})
                .Where(x => x.mr.Parent == typeRefHandle)
                .Where(x => _reader.GetString(x.mr.Name) == methodName)
                .Where(x => checkSignature(_reader.GetBlobReader(x.mr.Signature)))
                .Select(x => x.mrh)
                .FirstOrDefault();
        }

        var typeDefHandle = _reader.TypeDefinitions
            .FirstOrDefault(h => _reader.GetFullname(h) == fullTypeName);

        if (!IsNil(typeDefHandle))
        {
            return  _reader.GetTypeDefinition(typeDefHandle).GetMethods()
                .Select(mdh => new { mdh, md = _reader.GetMethodDefinition(mdh)})
                .Where(x => _reader.GetString(x.md.Name) == methodName)
                .Where(x => checkSignature(_reader.GetBlobReader(x.md.Signature)))
                .Select(x => x.mdh)
                .FirstOrDefault();
        }

        return default;
    }

    private static readonly byte[] MscorlibPublicKeyBlob = { 0xB7, 0x7A, 0x5C, 0x56, 0x19, 0x34, 0xE0, 0x89 };

    private static readonly string[] RuntimeNames = { "mscorlib", "System.Runtime", "System.Private.CoreLib", "netstandard" };

    private AssemblyReferenceHandle FindRuntimeReference()
    {
        foreach (var runtimeName in RuntimeNames)
        {
            var runtimeRef = _reader.AssemblyReferences
                .Where(r => _reader.GetString(_reader.GetAssemblyReference(r).Name) == runtimeName)
                .OrderByDescending(r => _reader.GetAssemblyReference(r).Version)
                .FirstOrDefault();

            if (!IsNil(runtimeRef))
                return runtimeRef;
        }

        return default;
    }

    /// <returns>A handle in the <em>output</em> metadata, ready to be used as a resolution scope.</returns>
    private AssemblyReferenceHandle FindOrCreateRuntimeReference()
    {
        var runtimeRef = FindRuntimeReference();

        // FindRuntimeReference searches the source, so its handle is a row id in the source AssemblyRef table.
        // Callers hand the result straight to the builder, where the same row id means a different assembly unless
        // the table happened to be imported in the same order. Translate it.
        if (!IsNil(runtimeRef))
            return Import(runtimeRef);

        // For now always creating ref to mscorlib
        // TODO: try to detect which runtime should be referenced

        runtimeRef = _builder.AddAssemblyReference(
            _builder.GetOrAddString("mscorlib"),
            new Version(4, 0, 0, 0),
            default, _builder.GetOrAddBlob(MscorlibPublicKeyBlob),
            default, default);

        Trace?.Invoke($"Created mscorlib assembly reference {RowId(runtimeRef)}");

        return runtimeRef;
    }
}
