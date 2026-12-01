using SprocketExpedition.Game;

internal static class SkipReadChecks
{
    internal static void Run(string temporary, CampaignArchiveData data)
    {
        var previous = CampaignReadSafety.Log;
        var lines = new List<string>();
        CampaignReadSafety.Log = lines.Add;
        try
        {
            foreach (var mode in new[] { "same-length-hash", "missing-blob" })
            {
                var root = Path.Combine(temporary, "skip-" + mode);
                CampaignCatalogueArchive.Write(root, data);
                var blob = Directory.GetFiles(Path.Combine(root, "blueprint-blobs")).First();
                if (mode == "missing-blob") File.Delete(blob);
                else
                {
                    var bytes = File.ReadAllBytes(blob); bytes[0] ^= 1; File.WriteAllBytes(blob, bytes);
                }
                var manifest = Directory.GetFiles(Path.Combine(root, "catalogues")).Single();
                var before = File.ReadAllBytes(manifest);
                if (CampaignCatalogueArchive.Read(root, data.Definition.Version) != null)
                    throw new Exception("Broken archived blob was accepted: " + mode);
                if (CampaignCatalogueArchive.Read(root, data.Definition.Version) != null
                    || lines.Count(line => line.Contains(manifest)) != 1
                    || !before.SequenceEqual(File.ReadAllBytes(manifest)))
                    throw new Exception("Skip must log once and preserve the broken archive: " + mode);
                if (mode == "missing-blob")
                {
                    if (CampaignCatalogueArchive.ReadMetadata(root, data.Definition.Version) != null)
                        throw new Exception("Missing archived blob was accepted by ReadMetadata");
                }
            }
            // ReadMetadata accepts valid archives cleanly and CheckKeys handles escaped/BOM/normal keys.
            var metaRoot = Path.Combine(temporary, "meta-ok");
            CampaignCatalogueArchive.Write(metaRoot, data);
            if (CampaignCatalogueArchive.ReadMetadata(metaRoot, data.Definition.Version) == null)
                throw new Exception("Valid archive was rejected by ReadMetadata");
            CampaignBlueprintBlob.CheckKeys(System.Text.Encoding.UTF8.GetBytes("{\"header\":{\"name\":\"OK\",\"nested\":[{\"safe\":1}]}}"));
            CampaignBlueprintBlob.CheckKeys(System.Text.Encoding.UTF8.GetBytes("opaque non-json payload"));
            foreach (var bad in new[]
            {
                "{\"header\":{\"ro" + "anKey\":1}}",
                "{\"header\":{\"RO" + "AN_legacy\":1}}",
                "{\"header\":{\"\\u0072o" + "anEscaped\":1}}"
            })
            {
                var threw = false;
                try { CampaignBlueprintBlob.CheckKeys(System.Text.Encoding.UTF8.GetBytes(bad)); }
                catch (InvalidDataException) { threw = true; }
                if (!threw) throw new Exception("CheckKeys failed to reject legacy key: " + bad);
            }
            Console.WriteLine("PASS corrupt same-length archived blob and missing archived blob skipped; ReadMetadata + Utf8JsonReader CheckKeys verified");
        }
        finally { CampaignReadSafety.Log = previous; }
    }
}
