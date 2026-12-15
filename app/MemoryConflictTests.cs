using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace NurFurDich;

internal static partial class SmokeTest
{
    private static async Task VerifyMemoryConflicts(string root)
    {
        var folder = Path.Combine(root, "Memory conflicts");
        var store = new StudyStore(folder);
        var answer = new ChatMessage("Du", "Ein Router verbindet IP-Netze.", []) { MemoryKey = Guid.NewGuid() };
        var course = new Workspace { Name = "Networking", Chats = [new() { Messages = [answer] }] };
        var other = new Workspace { Name = "Independent" };
        store.Data.Workspaces.AddRange([course, other]);
        store.Data.Api.Budget = store.Data.Api.InputPrice = store.Data.Api.OutputPrice = 1;
        store.Save();
        var empty = store.MemoryFor(course);
        var preference = new MemoryEntry(Guid.NewGuid(), "preference", "Short examples", true, DateTimeOffset.UtcNow);
        store.WriteMemory(course, empty with { Share = true, Collect = true, Entries = [preference] });
        var original = store.MemoryFor(course);
        var json = JsonSerializer.Serialize(original);
        Require(!json.Contains("FileHash") && !json.Contains("Origin"), "A profile included local revision metadata.");
        Reject(() => store.WriteMemory(course, empty with { Share = true }));
        Reject(() => store.EnsureMemoryCurrent(other, original));
        Reject(() => store.WriteMemory(other, original));

        using var endpoint = new TestEndpoint();
        using var http = new HttpClient(endpoint);
        var api = new OpenAi(store, http, () => "test-key");
        var question = "/wissen " + answer.Text;

        // Simulate an independent device changing only Memory/<id>.json during preparation.
        await BlockAfterChange(original, profile => profile with { Entries = [] });
        await BlockAfterChange(store.MemoryFor(course), profile => profile with { Share = false });
        await BlockAfterChange(store.MemoryFor(course), profile => profile with { Collect = false });
        Require(endpoint.Calls == 0 && store.Data.Charges.Count == 0, "A stale memory request was sent or billed.");
        Require(!store.MemoryFor(course).HasData, "External withdrawal of consent was not preserved.");

        // A reply was already in progress when the profile was cleared. The delayed
        // suggestion must never recreate the old profile or its sharing preferences.
        store.WriteMemory(course, new StudyMemory(true, true, [preference]));
        var sent = store.MemoryFor(course);
        endpoint.BeforeReply = () => ExternalEdit(profile => profile with { Collect = false, Share = false, Entries = [] });
        var response = await api.Send(course, question, CancellationToken.None, memory: sent);
        var proposal = sent.Suggest(response.Memory, answer) ?? throw new InvalidDataException("Missing suggestion.");
        Reject(() => store.WriteMemory(course, proposal));
        Require(endpoint.Calls == 1 && !store.MemoryFor(course).HasData, "A late reply restored a cleared profile.");

        // A stale manual clear must not delete a newer independent edit either.
        store.WriteMemory(course, new StudyMemory(false, false, [preference]));
        var editing = store.MemoryFor(course);
        ExternalEdit(profile => profile with { Entries = [preference with { Summary = "New preference" }] });
        Reject(() => store.WriteMemory(course, editing with { Entries = [] }));
        Require(store.MemoryFor(course).Entries.Single().Summary == "New preference", "A newer edit was lost.");

        void ExternalEdit(Func<StudyMemory, StudyMemory> change)
        {
            var peer = new StudyStore(folder);
            var item = peer.Data.Workspaces.Single(w => w.Id == course.Id);
            peer.WriteMemory(item, change(peer.MemoryFor(item)));
        }

        async Task BlockAfterChange(StudyMemory memory, Func<StudyMemory, StudyMemory> change)
        {
            try
            {
                await api.Send(course, question, CancellationToken.None, memory: memory, onSending: () => ExternalEdit(change));
            }
            catch (IOException) { return; }
            throw new InvalidDataException("Memory permissions were not rechecked before sending.");
        }

        static void Reject(Action operation)
        {
            try { operation(); }
            catch (IOException) { return; }
            throw new InvalidDataException("Stale or cross-workspace memory was accepted.");
        }
    }
}
