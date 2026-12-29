using System.IO.Compression;
using System.Text.Json;

namespace DdoMeter;

internal static class TraceParts
{
    public static byte[][] Read(ZipArchive zip,Guid id,string json){
        using var doc=JsonDocument.Parse(json);
        var hashes=doc.RootElement.GetProperty("sha256");
        if(doc.RootElement.GetProperty("header").GetProperty("runId").GetGuid()!=id ||
            hashes.GetArrayLength() is <1 or >32)throw new InvalidDataException("Invalid trace header.");
        var parts=new byte[hashes.GetArrayLength()][];
        for(int i=0;i<parts.Length;i++){
            var part=zip.GetEntry($"{i}.json");
            if(part==null || part.Length is <1 or >2097152)throw new InvalidDataException("Missing or oversized trace part.");
            using var stream=part.Open();
            stream.ReadExactly(parts[i]=new byte[(int)part.Length]);
            if(!string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(parts[i])),hashes[i].GetString(),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Trace checksum mismatch.");
        }
        return parts;
    }
}
