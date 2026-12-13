using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NurFurDich;

internal static class WorkspaceBackupTest
{
    internal static void Verify(string root)
    {
        var from = new StudyStore(Path.Combine(root, "source"));
        var workspace = new Workspace { Name = "Synthetic study", Notes = "Restore this note", Exam = new DateOnly(2027, 1, 12) };
        from.Data.Workspaces.Add(workspace);
        var documents = Enumerable.Range(1, 61).Select(index =>
        {
            var text = $"Synthetic study page {index}";
            var pdf = CreatePdf(text);
            return (new Material { Name = $"Study-{index}.pdf", Hash = Convert.ToHexString(SHA256.HashData(pdf)), Pages = [text] }, pdf);
        }).ToArray();
        var to = new StudyStore(Path.Combine(root, "target"));
        foreach (var batch in documents.Take(60).Chunk(12))
            from.CommitImport(workspace, batch);
        RoundTrip(60);
        from.CommitImport(workspace, [documents[60]]);
        RoundTrip(61);

        var legacyZip = Path.Combine(root, "legacy.zip");
        File.Copy(Path.Combine(root, "60.zip"), legacyZip);
        using (var zip = ZipFile.Open(legacyZip, ZipArchiveMode.Update))
        {
            var current = zip.GetEntry("Workspace.json")!;
            using (var source = current.Open())
            using (var legacy = zip.CreateEntry("Arbeitsbereich.json").Open())
                source.CopyTo(legacy);
            current.Delete();
        }
        VerifyCopy(to.Restore(legacyZip), 60);
        Console.WriteLine("PASS: legacy Arbeitsbereich.json archive and document references.");

        var invalidZip = Path.Combine(root, "bad-checksum.zip");
        File.Copy(Path.Combine(root, "60.zip"), invalidZip);
        using (var zip = ZipFile.Open(invalidZip, ZipArchiveMode.Update))
        {
            var entryName = $"PDF/{documents[59].Item1.Id:N}.pdf";
            zip.GetEntry(entryName)!.Delete();
            using var entry = zip.CreateEntry(entryName).Open();
            entry.Write(documents[0].pdf);
        }
        VerifyRejected(invalidZip, "checksum");

        var emptyZip = Path.Combine(root, "empty-pdf.zip");
        File.Copy(Path.Combine(root, "60.zip"), emptyZip);
        using (var zip = ZipFile.Open(emptyZip, ZipArchiveMode.Update))
        {
            var entryName = $"PDF/{documents[59].Item1.Id:N}.pdf";
            zip.GetEntry(entryName)!.Delete();
            zip.CreateEntry(entryName);
        }
        VerifyRejected(emptyZip, "missing a valid PDF");

        var destination = Path.Combine(root, "60.zip");
        var existingBackup = File.ReadAllBytes(destination);
        var empty = new Workspace { Name = "Synthetic damaged store" };
        from.Data.Workspaces.Add(empty);
        from.CommitImport(empty, [(new Material { Name = "Empty.pdf" }, Array.Empty<byte>())]);
        try
        {
            from.Export(empty, destination);
            throw new InvalidOperationException("An invalid PDF was exported.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("missing a valid PDF", StringComparison.Ordinal))
        {
            Require(File.ReadAllBytes(destination).SequenceEqual(existingBackup)
                && !Directory.EnumerateFiles(root, "60.zip.*.tmp").Any(),
                "An invalid export changed the existing backup or left a temporary archive.");
            Console.WriteLine("PASS: invalid export preserved the existing backup.");
        }

        var duplicateZip = Path.Combine(root, "duplicate-id.zip");
        File.Copy(Path.Combine(root, "60.zip"), duplicateZip);
        using (var zip = ZipFile.Open(duplicateZip, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("Workspace.json")!;
            Workspace invalid;
            using (var source = entry.Open())
                invalid = JsonSerializer.Deserialize<Workspace>(source)!;
            invalid.Materials[1].Id = invalid.Materials[0].Id;
            entry.Delete();
            using var output = zip.CreateEntry("Workspace.json").Open();
            JsonSerializer.Serialize(output, invalid);
        }
        VerifyRejected(duplicateZip, "invalid materials");

        void RoundTrip(int count)
        {
            var original = documents[count - 1].Item1;
            var goal = new StudyGoal(Guid.NewGuid(), original.Id, 1, "Remember this page");
            var source = new SourceRef(original.Id, 1);
            workspace.Goals = [goal];
            workspace.Evidence = [new Evidence(goal.Id, "Saved answer", 3, "Saved feedback", DateTimeOffset.UnixEpoch)];
            workspace.Chats = [new Conversation { Title = "Saved chat", Messages = [new ChatMessage("Tutor", "Saved chat line", [source])] }];
            workspace.Meta = [new ChatMessage("Tutor", "Saved note source", [source])];
            from.Save();
            var zipPath = Path.Combine(root, $"{count}.zip");
            from.Export(workspace, zipPath);
            using (var archive = ZipFile.OpenRead(zipPath))
                Require(archive.Entries.Count == count + 1, $"Export did not contain {count} PDFs and metadata.");
            Console.WriteLine($"Exported {count} synthetic PDFs.");
            VerifyCopy(to.Restore(zipPath), count);
            Console.WriteLine($"PASS: restored {count} PDFs with new IDs, identical bytes and metadata.");
        }

        void VerifyCopy(Workspace copy, int count)
        {
            Require(copy.Id != workspace.Id && copy.Materials.Count == count, "Restored workspace ID or document count is wrong.");
            Require(copy.Name == workspace.Name && copy.Notes == workspace.Notes && copy.Exam == workspace.Exam,
                "Workspace metadata changed during restore.");
            Require(copy.Materials.Select(material => material.Id).Distinct().Count() == count
                && !copy.Materials.Select(material => material.Id).Intersect(documents.Select(document => document.Item1.Id)).Any(),
                "Restored PDF IDs are not new and unique.");
            for (var index = 0; index < count; index++)
            {
                var (original, pdf) = documents[index];
                var material = copy.Materials[index];
                Require(original.Name == material.Name && original.Hash == material.Hash && original.Pages.SequenceEqual(material.Pages),
                    "Restored document metadata differs.");
                Require(File.ReadAllBytes(to.PdfPath(material.Id)).SequenceEqual(pdf), "Restored PDF bytes differ.");
            }

            var last = copy.Materials[^1].Id;
            var goal = copy.Goals.Single();
            Require(goal.MaterialId == last && goal.Page == 1 && goal.Text == "Remember this page"
                && copy.Evidence.Single().GoalId == goal.Id && copy.Evidence.Single().Answer == "Saved answer"
                && copy.Chats.Single().Title == "Saved chat"
                && copy.Chats.Single().Messages.Single().Sources.Single() == new SourceRef(last, 1)
                && copy.Meta.Single().Sources.Single() == new SourceRef(last, 1),
                "Study records or their document references changed during restore.");
            var reopened = new StudyStore(Path.Combine(root, "target"));
            Require(reopened.Data.ActiveWorkspace == copy.Id
                && reopened.Data.Workspaces.Single(saved => saved.Id == copy.Id).Materials.Select(material => material.Id)
                    .SequenceEqual(copy.Materials.Select(material => material.Id)),
                "The restored workspace did not survive reopen.");
        }

        void VerifyRejected(string archive, string reason)
        {
            var saved = File.ReadAllBytes(to.StatePath);
            var active = to.Data.ActiveWorkspace;
            var count = to.Data.Workspaces.Count;
            var directory = Path.Combine(root, "target", "PDF");
            var files = Directory.GetFiles(directory).Order().ToArray();
            try
            {
                to.Restore(archive);
                throw new InvalidOperationException($"Expected invalid backup rejection: {reason}");
            }
            catch (InvalidDataException error) when (error.Message.Contains(reason, StringComparison.Ordinal))
            {
                Require(to.Data.ActiveWorkspace == active && to.Data.Workspaces.Count == count
                    && File.ReadAllBytes(to.StatePath).SequenceEqual(saved)
                    && Directory.GetFiles(directory).Order().SequenceEqual(files),
                    "Invalid restore changed the existing store.");
                Console.WriteLine($"PASS: rejected {reason} and preserved the target store.");
            }
        }
    }

    private static byte[] CreatePdf(string text)
    {
        var content = $"BT /F1 12 Tf 12 100 Td ({text}) Tj ET\n";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 180 120] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            $"<< /Length {content.Length} >>\nstream\n{content}endstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            pdf.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static void Require(bool expected, string message)
    {
        if (!expected) throw new InvalidDataException(message);
    }
}
