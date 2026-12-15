using System.IO;
using System.Net.Http;

namespace NurFurDich;

internal static partial class SmokeTest
{
    private sealed class ConsentEndpoint(Action withdraw) : HttpMessageHandler
    {
        internal int Lookups, Posts;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/v1/models")
            {
                Lookups++;
                withdraw();
                return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"models":[{"slug":"local-test","display_name":"Test","visibility":"list"}]}""")
                });
            }
            Posts++;
            throw new InvalidDataException("A stale preference let the tutor send course text.");
        }
    }

    private static async Task VerifySourceConsent(string testRoot)
    {
        var root = Path.Combine(testRoot, "Consent");
        var store = new StudyStore(root);
        var course = new Workspace { Name = "Networking" };
        store.Data.Workspaces.Add(course);
        course.Materials.Add(new Material { Name = "Lesson.pdf", Pages = ["DNS löst Namen auf."] });
        var api = store.Data.Api;
        api.ShareSources = api.UseChatGptPlan = true;
        api.Budget = api.InputPrice = api.OutputPrice = 1m;
        store.Save();
        var external = new StudyStore(root);
        using var handler = new ConsentEndpoint(() =>
        {
            external.Data.Api.ShareSources = false;
            external.Save();
        });
        using var client = new HttpClient(handler);
        var tutor = new OpenAi(store, client, () => "test-key", _ => Task.FromResult("test-plan"));
        foreach (bool plan in new[] { true, false })
        {
            api.UseChatGptPlan = plan;
            try
            {
                await tutor.Send(course, "Was ist DNS?", CancellationToken.None);
                throw new InvalidDataException("Source consent was not checked.");
            }
            catch (IOException error) when (error.Message.Contains("sharing settings")) { }
        }
        Require(handler.Lookups == 1 && handler.Posts == 0 && tutor.Reserved == 0 &&
            !new StudyStore(root).Data.Api.ShareSources, "Revoked source sharing was ignored or replaced.");
    }

    private static async Task VerifyBudgetReservations(string root)
    {
        await VerifySourceConsent(root);
        var profile = Path.Combine(root, "Budget holds");
        var store = new StudyStore(profile);
        var course = new Workspace { Name = "Demo" };
        store.Data.Workspaces.Add(course);
        store.Data.Api.Budget = store.Data.Api.InputPrice = store.Data.Api.OutputPrice = 1;
        store.Save();
        using var endpoint = new TestEndpoint();
        using var client = new HttpClient(endpoint);
        var api = new OpenAi(store, client, () => "test-key") { OutputLimit = 256 };
        async Task Cancelled(CancellationToken token)
        {
            try
            {
                await api.Send(course, "Wie geht es dir?", token);
                throw new InvalidOperationException("Request did not cancel.");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }
        await Cancelled(new CancellationToken(true));
        Require(store.Data.Charges.Count == 0 && endpoint.Calls == 0, "An unsent question reserved money.");

        using var cancel = new CancellationTokenSource();
        endpoint.BeforeReply = () =>
        {
            var active = api.Reservations.Single();
            try
            {
                api.Reconcile(active, 0);
                throw new InvalidDataException("A live request allowed early settlement.");
            }
            catch (InvalidOperationException) { }
            cancel.Cancel();
            cancel.Token.ThrowIfCancellationRequested();
        };
        await Cancelled(cancel.Token);
        Require(endpoint.Calls == 1 && api.Reserved > 0 && api.Used == 0 && api.Available == 1 - api.Reserved,
            "Interrupted API usage was treated as settled or ignored.");
        store = new StudyStore(profile);
        api = new OpenAi(store, client, () => "test-key");
        var hold = api.Reservations.Single();
        var saved = File.ReadAllBytes(store.StatePath);
        using (File.OpenRead(store.StatePath))
        {
            try
            {
                api.Reconcile(hold, 0);
                throw new InvalidDataException("A locked file accepted a budget change.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        Require(api.Reserved == hold.Amount && saved.SequenceEqual(File.ReadAllBytes(store.StatePath)),
            "Failed reconciliation changed a reservation.");
        store.Data.Api.Budget = hold.Amount;
        endpoint.BeforeReply = null;
        try
        {
            await api.Send(store.Data.Workspaces.Single(), "Wie geht es dir?", CancellationToken.None);
            throw new InvalidDataException("A reservation could be spent twice.");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("Monatsbudget")) { }
        Require(endpoint.Calls == 1, "Budget check happened too late.");
        api.Reconcile(hold, 0.0001m);
        Require(api.Reserved == 0 && api.Used == 0.0001m &&
            new StudyStore(profile).Data.Charges.Single() is { ReservedAt: null, Amount: 0.0001m },
            "Confirmed cost was not saved.");
        try
        {
            api.Reconcile(hold, 0);
            throw new InvalidDataException("A settled charge was removed.");
        }
        catch (InvalidOperationException) { }
        var unknown = new ApiCharge(Guid.NewGuid(), OpenAi.Month, .01m) { ReservedAt = DateTimeOffset.UtcNow };
        store.Data.Charges.Add(unknown);
        api.Reconcile(unknown, 0);
        Require(new StudyStore(profile).Data.Charges.Count == 1 && api.Reserved == 0 && api.Used == 0.0001m,
            "Confirming zero usage did not release just the selected hold.");
    }
}
