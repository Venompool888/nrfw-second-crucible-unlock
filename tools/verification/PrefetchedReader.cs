// Only linked into metadata audit executables by Audit.targets. Read the
// same PE once instead of mapping file sections for each GetMethodBody.
global using PEReader = NrfwVerification.PrefetchedReader;
using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace NrfwVerification;

internal sealed class PrefetchedReader : IDisposable
{
    private readonly System.Reflection.PortableExecutable.PEReader reader;

    public PrefetchedReader(Stream stream) =>
        reader = new(stream, PEStreamOptions.PrefetchEntireImage);

    public bool HasMetadata => reader.HasMetadata;
    public MetadataReader GetMetadataReader() => reader.GetMetadataReader();
    public MethodBodyBlock GetMethodBody(int rva) => reader.GetMethodBody(rva);
    public void Dispose() => reader.Dispose();
}
