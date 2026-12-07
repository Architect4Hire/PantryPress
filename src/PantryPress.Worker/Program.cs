using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using PantryPress.Domain.Integrations.DevelopmentMail;
using PantryPress.Domain.Managers.Idempotency;
using PantryPress.Domain.Managers.Persistence;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Modules.Accounts;
using PantryPress.Domain.Modules.Media;
using PantryPress.Domain.Modules.Posts;
using PantryPress.Domain.Modules.Recipes;
using PantryPress.Domain.Modules.Sites;
using PantryPress.Worker.Outbox;

// A web host only so the orchestrator can probe /health and /alive; the Worker serves no other HTTP.
var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddApplicationClock();

// The database through the Aspire client, as ApiService has it. The context refuses to build without the pinned
// Identity schema, even in a host that never touches an account (PP1.1).
// One context per scope, never pooled: a site job's scope has its own site (PP2.5).
builder.Services.AddAccountsIdentitySchema();
builder.Services.AddPantryPressDbContext((services, options) => options.UseSqlServer(
    services.GetRequiredService<IConfiguration>().GetConnectionString("pantrypress")
        ?? throw new InvalidOperationException("The Worker has no pantrypress connection string.")));
builder.EnrichSqlServerDbContext<PantryPressDbContext>();

// Account email needs a provider. Locally that is the development sink (PP1.2a); elsewhere there is none until Azure
// Communication Services arrives at PP13.1. Without one the Worker claims no account email: it waits in the outbox,
// visible in the backlog gauge and reported here as degraded, while everything else the Worker does carries on (PP1.12).
var sendsEmail = builder.Environment.IsDevelopment();
if (sendsEmail)
{
    builder.Services.AddDevelopmentMailSink(options => builder.Configuration.GetSection("DevelopmentMail").Bind(options));
}
else
{
    builder.Services.AddHealthChecks().AddCheck(
        "account-email",
        () => HealthCheckResult.Degraded("No email provider yet (PP13.1): account email waits in the outbox."));
}

// Accounts' share of the Worker: account email from the outbox, with the links in it (PP1.10b), and the housekeeping
// the sweep runs (PP1.12). Data protection carries the API's application name, because the API checks the links made
// here. Locally both read the developer profile's key ring; anywhere else the two hosts share a ring only once PP19
// persists it behind Key Vault, so a Worker that would send email there without one refuses to start - every link it
// made would fail at the API.
builder.Services.AddDataProtection().SetApplicationName("PantryPress");
builder.Services.AddOptions<KeyManagementOptions>()
    .Validate(
        keys => builder.Environment.IsDevelopment() || !sendsEmail || keys.XmlRepository is not null,
        "Email outside Development needs the key ring ApiService shares (PP19): links made here would not validate there.")
    .ValidateOnStart();
builder.Services.AddAccountsWorker(builder.Configuration.GetSection("Accounts"), sendsEmail);

// Sites' share: invitation email from the outbox, with the link to join in it (PP2.11) - the first site message, whose
// delivery scope enters the site it was staged under. Its links are checked by the API too, under the same key ring and
// the same rule about where the Worker may send them from, and they open the one origin account links open,
// Accounts:AppBaseUrl (auth.md; PP2.14).
builder.Services.AddSitesWorker(builder.Configuration.GetSection("Accounts"), sendsEmail);

// Posts' share: a post whose time has come is published from the outbox, which held its message until then (PP5.16), through
// the same publisher a publish now takes. What that publish asks of other modules comes through their narrow registrations:
// Recipes' freeze and readiness, Accounts' publishing eligibility (ACCT-001), Sites' membership on the entered site, and which
// photos Media says that site may use (PP6.1a).
builder.Services.AddRecipePublishing();
builder.Services.AddMediaReferences();
builder.Services.AddAccountPublishingEligibility();
builder.Services.AddSiteMembership();
builder.Services.AddPostsWorker();

// Media's share: the malware scanning gate (MED-001, PSEC-006; PP6.3). An uploaded photo's scan is looked for from the outbox,
// a clean one is copied into the originals and accepted, and a refused one's files are removed. Through the blob store - Azurite
// locally, the product's own account with a managed identity in Azure - with no readiness check, as ApiService has it: storage
// being away delays a scan, which the outbox retries, and stops nothing else the Worker does. The SDK's own retries are this
// provider's resilience, since ServiceDefaults' HTTP resilience never reaches its pipeline: three, each try at most 30 seconds
// - ample for a four-mebibyte block - so a store that is away holds an outbox batch for two minutes a call at most, and the
// outbox's own backoff spaces the looks after that. Locally, where no Defender scans Azurite, a stand-in reads the file
// instead (Development only, and only against the emulator's account).
builder.AddAzureBlobServiceClient(
    "blobs",
    settings => settings.DisableHealthChecks = true,
    client => client.ConfigureOptions(options =>
    {
        options.Retry.Mode = Azure.Core.RetryMode.Exponential;
        options.Retry.MaxRetries = 3;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(30);
    }));
builder.Services.AddMediaScanning(useDevelopmentScanner: builder.Environment.IsDevelopment());

// Each accepted photo is read into its normalized copy and made ready (PP6.4). Registering it loads the photo reader's
// security policy at once and proves it holds, so a Worker where it would not hold stops here.
builder.Services.AddMediaNormalizing();

// ...and each ready photo's copy becomes what readers are sent: every width and format, and its pin (PP6.5). Registering it
// also proves this build can write all three, so a Worker that could make no file stops here rather than later.
builder.Services.AddMediaDerivatives();

// ...and what no photo's plan names any more - a pin a moved focal point left, a deleted photo's leftovers - is swept once the
// grace period has passed (MED-004; PP6.7). In dry run everywhere until Media:Sweep:Remove is set: it reports what it would
// remove, and removes nothing.
builder.Services.AddMediaSweep(builder.Configuration.GetSection(MediaSweepOptions.Section));

// The outbox dispatcher and the sweep that also purges expired idempotency keys and sign-outs (PP1.10, PP1.12).
builder.Services.AddIdempotency(builder.Configuration.GetSection("Idempotency"));
builder.Services.AddOutboxDispatcher(builder.Configuration.GetSection("Outbox"));

var app = builder.Build();
app.MapDefaultEndpoints();

app.Run();
