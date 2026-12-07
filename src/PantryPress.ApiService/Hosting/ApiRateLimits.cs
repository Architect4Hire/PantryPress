using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Managers.Tenancy;

namespace PantryPress.ApiService.Hosting;

/// <summary>Origin rate limits for the account routes, from the <c>RateLimits</c> configuration section.</summary>
public sealed class ApiRateLimitOptions
{
    /// <summary>
    /// Requests per minute from one address for the anonymous account routes (sign-up, confirm, resend, forgot,
    /// reset). Per-address since PP1.8 put a trusted-proxy step in front of it: these routes arrive through the
    /// gateway's proxy, which vouches for the browser's address, so one caller can no longer spend everyone's
    /// allowance. Per-address email limits still belong to the Accounts facades, and aggregate volume to the edge
    /// (PP9).
    /// </summary>
    public int AnonymousAccountPerIpPerMinute { get; set; } = 30;

    /// <summary>Requests per minute for one signed-in account on its own account routes.</summary>
    public int SignedInAccountPerMinute { get; set; } = 30;

    /// <summary>
    /// Requests per minute for one signed-in account listing its sites or reading one (PP2.10). Its own allowance, so
    /// neither typing an address nor creating a site spends it.
    /// </summary>
    public int SitesPerAccountPerMinute { get; set; } = 60;

    /// <summary>
    /// Requests per minute for one signed-in account asking whether an address is free, which an admin app may do as the
    /// blogger types (PP2.10).
    /// </summary>
    public int SlugChecksPerAccountPerMinute { get; set; } = 120;

    /// <summary>
    /// Sites one signed-in account may create in an hour (PP2.10). A slug is never reissued once a site has held it, so
    /// this is the brake on one account taking addresses it does not mean to use, until PP14's entitlements cap the
    /// number of sites and PP19.9 adds new-site velocity limits. A refused create still counts.
    /// </summary>
    public int SiteCreatesPerAccountPerHour { get; set; } = 5;

    /// <summary>
    /// Invitations one signed-in account may send in an hour (PP2.11). Each sends an email to an address the account typed,
    /// so this is the brake on using PantryPress to mail strangers, beside each site's cap on open invitations
    /// (<c>Sites:MaxOpenInvitations</c>). A refused invitation still counts.
    /// </summary>
    public int InvitesPerAccountPerHour { get; set; } = 20;

    /// <summary>Invitations one signed-in account may try to accept in an hour (PP2.11).</summary>
    public int InvitationAcceptsPerAccountPerHour { get; set; } = 20;

    /// <summary>Requests per minute for one Owner reading a site's members (PP2.11b).</summary>
    public int SiteMembersPerAccountPerMinute { get; set; } = 60;

    /// <summary>
    /// Role changes, removals, and review-policy changes one Owner may make in a minute (PP2.11b, PP5.17), across their
    /// sites: each changes who may do what on a site. Its own allowance, so reading the list never spends it. A refused
    /// change still counts.
    /// </summary>
    public int SiteMemberChangesPerAccountPerMinute { get; set; } = 30;

    /// <summary>
    /// Pasted ingredient or step lists one signed-in account may have read in a minute (PP4.6), across its sites. A
    /// blogger pastes now and then; each paste reads up to 200 lines, so this bounds the work one account can ask for.
    /// </summary>
    public int RecipePastesPerAccountPerMinute { get; set; } = 30;

    /// <summary>Recipe reads - one recipe, or a page of the list - one signed-in account may make in a minute (PP4.11).</summary>
    public int RecipeReadsPerAccountPerMinute { get; set; } = 120;

    /// <summary>
    /// Saves of a recipe's working copy, archives, and restores one signed-in account may make in a minute (PP4.11), across
    /// its sites. The editor autosaves within two seconds of a pause (PNFR-007), so this leaves room for two tabs typing.
    /// </summary>
    public int RecipeSavesPerAccountPerMinute { get; set; } = 120;

    /// <summary>Recipes one signed-in account may create or duplicate in a minute (PP4.11), across its sites.</summary>
    public int RecipeCreatesPerAccountPerMinute { get; set; } = 30;

    /// <summary>
    /// Recipe previews one signed-in account may ask for in a minute (PP4.15), across its sites. The editor asks once after
    /// each save that changed the recipe, and again for a new number of servings; each preview scales and converts every
    /// line fifteen times, so this bounds the work one account can ask for.
    /// </summary>
    public int RecipePreviewsPerAccountPerMinute { get; set; } = 60;

    /// <summary>
    /// Reads of a site's categories or tags - a page of either list, or the starter offer - one signed-in account may make
    /// in a minute (PP5.5). The post editor's sidebar reads both lists when it opens, so this leaves room for a few tabs.
    /// </summary>
    public int PostTermReadsPerAccountPerMinute { get; set; } = 120;

    /// <summary>
    /// Changes to a site's categories and tags - adding, renaming, removing, and adding from the starter offer - one
    /// signed-in account may make in a minute (PP5.5), across its sites. Its own allowance, so reading the lists never
    /// spends one. Arranging shelves is occasional work; a refused change still counts.
    /// </summary>
    public int PostTermChangesPerAccountPerMinute { get; set; } = 60;

    /// <summary>
    /// Post reads - one post, a page of the list, or a page of the people a post may be by (PP5.19) - one signed-in account
    /// may make in a minute (PP5.6). The editor reads
    /// a post once when it opens it, and the list once per page, so this leaves room for a few tabs.
    /// </summary>
    public int PostReadsPerAccountPerMinute { get; set; } = 120;

    /// <summary>
    /// Saves of a post's working copy, and deleting or putting one back, one signed-in account may make in a minute
    /// (PP5.6), across its sites. The editor has no Save button and autosaves within two seconds of a pause (PNFR-007), so
    /// the allowance is a writer's hands rather than a person's patience: about thirty saves a minute per tab, which leaves
    /// room for a few. Its own allowance, so reading never spends one; a refused save still counts.
    /// </summary>
    public int PostSavesPerAccountPerMinute { get; set; } = 120;

    /// <summary>Posts one signed-in account may create in a minute (PP5.6), across its sites.</summary>
    public int PostCreatesPerAccountPerMinute { get; set; } = 30;

    /// <summary>
    /// Comparisons of two versions of a post one signed-in account may ask for in a minute (PP5.12), across its sites. A
    /// comparison reads and re-checks every block of both versions and matches them block by block, so it is the dearest
    /// read a post has (PP5.4 measured about 2,000 block checks and 4 MB at the largest post), and it has an allowance of
    /// its own rather than spending the post reads the editor needs. A person opens one version at a time.
    /// </summary>
    public int PostComparesPerAccountPerMinute { get; set; } = 30;

    /// <summary>
    /// Publish readiness checks one signed-in account may ask for in a minute (POST-006; PP5.13), across its sites. A check
    /// reads the post's body, its photos, and the working copy of every recipe its cards name - up to ten, each several reads - so it
    /// has an allowance of its own rather than spending the post reads the editor needs. A person asks before publishing,
    /// and the publish panel asks again after a save (PP5.18), not on every keystroke.
    /// </summary>
    public int PostReadinessChecksPerAccountPerMinute { get; set; } = 30;

    /// <summary>
    /// Publishes, take-downs, schedules, cancels, and review submits, approvals, and returns one signed-in account may ask for
    /// in a minute (POST-005, POST-010; PP5.14, PP5.16, PP5.17), across its sites, all seven routes from one allowance. A publish reads the readiness check, freezes every recipe the post's cards name - up to
    /// ten - and writes a revision, so it has an allowance of its own rather than spending the saves the editor needs. A
    /// person publishes a post now and then, not every pause.
    /// </summary>
    public int PostPublishesPerAccountPerMinute { get; set; } = 30;

    /// <summary>
    /// Photos one signed-in account may upload in a minute (MED-001; PP6.2), across its sites. Each is up to 20 MB streamed to
    /// storage, so it has an allowance of its own; twenty a minute is a person choosing a handful of photos at once, several
    /// times over. How much a site may keep is its quota's (PP6.8). Counted before a byte of the photo is read.
    /// </summary>
    public int PhotoUploadsPerAccountPerMinute { get; set; } = 20;

    /// <summary>
    /// Photo uploads one signed-in account may have streaming at once (PP6.2). Each holds a few mebibytes of buffers until its
    /// last byte is stored, so a slow client - or several - may not pin more than this many; the rest are refused at once
    /// rather than queued, and told to try again shortly.
    /// </summary>
    public int PhotoUploadsAtOncePerAccount { get; set; } = 2;

    /// <summary>
    /// Photo uploads this ApiService instance may have streaming at once, whoever sends them (PP6.8, owner-approved). Each holds
    /// about 8 to 10 MiB until its last byte is stored - the store's two 4 MiB blocks in flight, and the server's own buffers -
    /// so sixteen is about 160 MiB, which fits the smallest instance (0.5 GiB) beside everything else it does. The rest are
    /// refused at once, as one account's past its own two are, and told to try again shortly.
    /// </summary>
    public int PhotoUploadsAtOncePerInstance { get; set; } = 16;

    /// <summary>
    /// Photo uploads one site may have streaming at once on this instance, whoever of its members sends them (PP6.8, from the
    /// isolation review; tenancy.md rule 8): a quarter of <see cref="PhotoUploadsAtOncePerInstance"/>, so no one site - nor a
    /// few - can hold every place and keep the others' bloggers from uploading. Two members at their own two each fill it.
    /// </summary>
    public int PhotoUploadsAtOncePerSite { get; set; } = 4;

    /// <summary>
    /// Reads of a site's photo library one signed-in account may make in a minute (PP6.6): a page of the list, or one photo.
    /// The library and the editor's picker read a page at a time, and a photo's panel reads it once, so this leaves room for
    /// a few tabs, as the post reads' does.
    /// </summary>
    public int PhotoReadsPerAccountPerMinute { get; set; } = 120;

    /// <summary>
    /// Changes to a site's photos one signed-in account may make in a minute (PP6.6): saving a photo's words or focal point,
    /// which the library saves as it is typed, as an editor autosaves. Its own allowance, so reading never spends one; a
    /// refused change still counts.
    /// </summary>
    public int PhotoChangesPerAccountPerMinute { get; set; } = 120;

    /// <summary>
    /// Photo deletes one signed-in account may make in a minute (PP6.6). Each asks where the photo is used, which until
    /// PP6.7's index reads the text of the site's posts, so it has an allowance of its own, well below the words' autosave:
    /// thirty a minute is a person clearing out a library by hand.
    /// </summary>
    public int PhotoDeletesPerAccountPerMinute { get; set; } = 30;

    /// <summary>
    /// Photo previews one signed-in account may be shown in a minute (PP6.9a): each is one small picture the library or the
    /// picker draws, a page of up to fifty at a time, which the browser keeps for a day. Its own allowance, so a page of
    /// pictures never spends the library's reads: three hundred is six full pages a minute.
    /// </summary>
    public int PhotoPreviewsPerAccountPerMinute { get; set; } = 300;

    /// <summary>
    /// Requests per minute for one signed-in account on any route that names a site, counted ahead of the site policy
    /// (PP2.14). The route's own allowance counts only what the policy lets in; this one counts the membership lookups
    /// themselves, refused ones included, since each is a database read whatever it answers. Set above the sum of today's
    /// site routes' own per-minute allowances, so it binds only on a caller probing sites it does not belong to; every
    /// later prompt that adds a site route (autosave, media) checks it still is. PP4.11 raised it from 300 when the recipe
    /// routes brought the sum to about 470 (reading a site 60, members 60 and 30, invitations 20 an hour, paste 30, recipe
    /// reads 120, saves 120, and creates 30); PP4.15's previews (60) brought it to about 530; PP5.5's category and tag
    /// routes (120 and 60) bring it to about 710, so it is raised again, to 800; PP5.6's post routes (reads 120, saves
    /// 120, creates 30) bring it to about 980, so it is raised to 1,100; PP5.12's comparisons (30) bring it to about 1,010,
    /// which it still clears. The history list and a restore spend the post read and save allowances. PP5.13's readiness checks
    /// (30) bring it to about 1,040, and PP5.14's publishes (30) to about 1,070, which it still clears. PP5.16's schedule
    /// and cancel spend the publishes' allowance, so the sum stays about 1,070, as do PP5.17's submit, approve, and return;
    /// its review policy spends the member changes'. PP5.19's list of people a post may be by spends the post reads'. PP6.2's
    /// photo uploads (20) bring it to about 1,090, which it still clears. PP6.6's library reads (120), changes (120), and
    /// deletes (30) bring it to about 1,360, so it is raised to 1,500. PP6.8's storage read spends the library reads', so the
    /// sum stays about 1,360. PP6.9a's photo previews (300) bring it to about 1,660, so it is raised to 1,800.
    /// </summary>
    public int SiteLookupsPerAccountPerMinute { get; set; } = 1_800;

    /// <summary>
    /// Requests per minute across every caller for the internal sign-in routes. Deliberately still a global ceiling:
    /// only the gateway can reach this surface, it calls with a client of its own rather than through its proxy, and
    /// it already limits sign-in per address at the browser's end (PP1.8). This is the backstop behind that.
    /// </summary>
    public int SignInPerMinute { get; set; } = 300;

    /// <summary>
    /// Requests per minute across every caller for the internal session checks - whether a session still stands, and
    /// signing one out (PP1.12). Its own ceiling, never the sign-in one: every admin page load asks, and a busy platform
    /// must neither crowd out sign-in nor have a sign-out refused. The gateway limits both per address in front of it.
    /// </summary>
    public int SessionChecksPerMinute { get; set; } = 6_000;
}

internal static class ApiRateLimits
{
    public const string AnonymousAccount = "account-anonymous";
    public const string SignedInAccount = "account-signed-in";
    public const string SignIn = "account-sign-in";
    public const string SessionCheck = "account-session-check";
    public const string Sites = "sites-signed-in";
    public const string SlugCheck = "sites-slug-check";
    public const string SiteCreate = "sites-create";
    public const string SiteInvite = "sites-invite";
    public const string InvitationAccept = "sites-invitation-accept";
    public const string SiteMemberList = "sites-members";
    public const string SiteMemberChange = "sites-member-change";
    public const string RecipePaste = "recipes-paste";
    public const string RecipeRead = "recipes-read";
    public const string RecipeSave = "recipes-save";
    public const string RecipeCreate = "recipes-create";
    public const string RecipePreview = "recipes-preview";
    public const string PostTermRead = "post-terms-read";
    public const string PostTermChange = "post-terms-change";
    public const string PostRead = "posts-read";
    public const string PostSave = "posts-save";
    public const string PostCreate = "posts-create";
    public const string PostCompare = "posts-compare";
    public const string PostReadiness = "posts-readiness";
    public const string PostPublish = "posts-publish";
    public const string PhotoUpload = "media-upload";
    public const string PhotoRead = "media-read";
    public const string PhotoChange = "media-change";
    public const string PhotoDelete = "media-delete";
    public const string PhotoPreview = "media-preview";

    /// <summary>The words of a 429 from a limit on how many run at once (PP6.2, PP6.8), which says to try again in seconds.</summary>
    public const string BusyTitle = "We're busy just now. Please try again in a moment.";

    /// <summary>One shared bucket for a request whose address this service cannot see.</summary>
    private const string UnknownAddress = "unknown";

    public static IServiceCollection AddApiRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ApiRateLimitOptions>()
            .Bind(configuration)
            .Validate(
                o => o.AnonymousAccountPerIpPerMinute > 0 && o.SignedInAccountPerMinute > 0 && o.SitesPerAccountPerMinute > 0
                    && o.SlugChecksPerAccountPerMinute > 0 && o.SiteCreatesPerAccountPerHour > 0
                    && o.InvitesPerAccountPerHour > 0 && o.InvitationAcceptsPerAccountPerHour > 0
                    && o.SiteMembersPerAccountPerMinute > 0 && o.SiteMemberChangesPerAccountPerMinute > 0
                    && o.RecipePastesPerAccountPerMinute > 0 && o.RecipeReadsPerAccountPerMinute > 0
                    && o.RecipeSavesPerAccountPerMinute > 0 && o.RecipeCreatesPerAccountPerMinute > 0
                    && o.RecipePreviewsPerAccountPerMinute > 0
                    && o.PostTermReadsPerAccountPerMinute > 0 && o.PostTermChangesPerAccountPerMinute > 0
                    && o.PostReadsPerAccountPerMinute > 0 && o.PostSavesPerAccountPerMinute > 0
                    && o.PostCreatesPerAccountPerMinute > 0 && o.PostComparesPerAccountPerMinute > 0
                    && o.PostReadinessChecksPerAccountPerMinute > 0 && o.PostPublishesPerAccountPerMinute > 0
                    && o.PhotoUploadsPerAccountPerMinute > 0 && o.PhotoUploadsAtOncePerAccount > 0
                    && o.PhotoUploadsAtOncePerInstance > 0 && o.PhotoUploadsAtOncePerSite > 0
                    && o.PhotoReadsPerAccountPerMinute > 0 && o.PhotoChangesPerAccountPerMinute > 0
                    && o.PhotoDeletesPerAccountPerMinute > 0 && o.PhotoPreviewsPerAccountPerMinute > 0
                    && o.SiteLookupsPerAccountPerMinute > 0 && o.SignInPerMinute > 0
                    && o.SessionChecksPerMinute > 0,
                "Rate limits must be positive.")
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            // Partitioned by the address the gateway vouches for (ForwardedClient). A request whose address we
            // cannot see shares one bucket, so an unknown address is never a way around the limit.
            options.AddPolicy(AnonymousAccount, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                var address = context.Connection.RemoteIpAddress?.ToString() ?? UnknownAddress;
                return RateLimitPartition.GetFixedWindowLimiter(address, _ => PerMinute(limits.AnonymousAccountPerIpPerMinute));
            });

            options.AddPolicy(SignIn, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(SignIn, _ => PerMinute(limits.SignInPerMinute));
            });

            options.AddPolicy(SessionCheck, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(SessionCheck, _ => PerMinute(limits.SessionChecksPerMinute));
            });

            // Partitioned by account; an unauthenticated caller is turned away by [Authorize] before it matters, but
            // shares one small partition in case a route forgets it.
            options.AddPolicy(SignedInAccount, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                var key = context.User.TryGetAccountId(out var account) ? account.ToString() : "anonymous";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => PerMinute(limits.SignedInAccountPerMinute));
            });

            // The site routes, partitioned by account as well, each with its own allowance (PP2.10). A route that names a
            // site is authorized first (PP2.3), so a refused site lookup is not counted here: its answer reveals nothing,
            // and whether a site lives at an address is public through the site itself. The lookups are counted ahead of
            // authorization instead, by UseSiteLookupLimit (PP2.14).
            options.AddPolicy(Sites, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.SitesPerAccountPerMinute));
            });

            options.AddPolicy(SlugCheck, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.SlugChecksPerAccountPerMinute));
            });

            options.AddPolicy(SiteCreate, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerHour(limits.SiteCreatesPerAccountPerHour));
            });

            // Invitations, per account like the rest (PP2.11). Inviting is authorized first, so only an Owner's request is
            // counted; accepting names no site, and every attempt is.
            options.AddPolicy(SiteInvite, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerHour(limits.InvitesPerAccountPerHour));
            });

            options.AddPolicy(InvitationAccept, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    AccountKey(context),
                    _ => PerHour(limits.InvitationAcceptsPerAccountPerHour));
            });

            // A site's members, per account (PP2.11b). Every route is an Owner's, authorized first, so only an Owner's
            // request is counted.
            options.AddPolicy(SiteMemberList, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.SiteMembersPerAccountPerMinute));
            });

            options.AddPolicy(SiteMemberChange, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    AccountKey(context),
                    _ => PerMinute(limits.SiteMemberChangesPerAccountPerMinute));
            });

            // Paste-to-parse, per account (PP4.6). Authorized first, so only a member's request is counted.
            options.AddPolicy(RecipePaste, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.RecipePastesPerAccountPerMinute));
            });

            // The recipe routes, per account (PP4.11), each kind with its own allowance so reading never spends a save.
            // Authorized first, so only a member's request is counted.
            options.AddPolicy(RecipeRead, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.RecipeReadsPerAccountPerMinute));
            });

            options.AddPolicy(RecipeSave, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.RecipeSavesPerAccountPerMinute));
            });

            options.AddPolicy(RecipeCreate, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.RecipeCreatesPerAccountPerMinute));
            });

            // The editor's preview (PP4.15), its own allowance so previewing never spends a read or a save.
            options.AddPolicy(RecipePreview, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.RecipePreviewsPerAccountPerMinute));
            });

            // A site's categories and tags (PP5.5), per account, reading and changing with their own allowances, so the
            // editor's sidebar reading both lists never spends a change. Authorized first, so only a member's request is
            // counted.
            options.AddPolicy(PostTermRead, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PostTermReadsPerAccountPerMinute));
            });

            options.AddPolicy(PostTermChange, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(
                    AccountKey(context),
                    _ => PerMinute(limits.PostTermChangesPerAccountPerMinute));
            });

            // A site's posts (PP5.6), per account: reading, saving, and creating with their own allowances, so the editor's
            // autosave never spends a read and a runaway client cannot fill the site with posts.
            options.AddPolicy(PostRead, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PostReadsPerAccountPerMinute));
            });

            options.AddPolicy(PostSave, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PostSavesPerAccountPerMinute));
            });

            options.AddPolicy(PostCreate, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PostCreatesPerAccountPerMinute));
            });

            options.AddPolicy(PostCompare, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PostComparesPerAccountPerMinute));
            });

            options.AddPolicy(PostReadiness, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PostReadinessChecksPerAccountPerMinute));
            });

            options.AddPolicy(PostPublish, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PostPublishesPerAccountPerMinute));
            });

            // A site's photo uploads (PP6.2), per account, on their own allowance - each streams up to 20 MB to storage - and
            // only so many at once, since each holds its buffers until its last byte is stored.
            options.AddPolicy(PhotoUpload, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.Get(AccountKey(context), _ => RateLimiter.CreateChained(
                    new FixedWindowRateLimiter(PerMinute(limits.PhotoUploadsPerAccountPerMinute)),
                    new ConcurrencyLimiter(new ConcurrencyLimiterOptions
                    {
                        PermitLimit = limits.PhotoUploadsAtOncePerAccount,
                        QueueLimit = 0,
                    })));
            });

            // A site's photo library (PP6.6), per account: reading, changing words and focal point, and deleting - which asks
            // where a photo is used - each on an allowance of its own.
            options.AddPolicy(PhotoRead, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PhotoReadsPerAccountPerMinute));
            });

            options.AddPolicy(PhotoChange, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PhotoChangesPerAccountPerMinute));
            });

            options.AddPolicy(PhotoDelete, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PhotoDeletesPerAccountPerMinute));
            });

            // A photo's preview (PP6.9a), per account, apart from the library's reads: a page of pictures is many at once.
            options.AddPolicy(PhotoPreview, context =>
            {
                var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter(AccountKey(context), _ => PerMinute(limits.PhotoPreviewsPerAccountPerMinute));
            });

            // Every photo upload this instance is streaming (PP6.8): at most so many in all, and at most so many of one site's -
            // the site the route's policy entered, keyed as everything of a site's is (tenancy.md rule 8) - so no site can
            // hold every place. Before any route's own limit, so an upload refused here spends none of its account's
            // allowance. Every other route passes untouched.
            options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    if (!IsPhotoUpload(context))
                    {
                        return RateLimitPartition.GetNoLimiter(string.Empty);
                    }

                    var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                    return RateLimitPartition.GetConcurrencyLimiter(PhotoUpload, _ => AtOnce(limits.PhotoUploadsAtOncePerInstance));
                }),
                PartitionedRateLimiter.Create<HttpContext, string>(context =>
                {
                    if (!IsPhotoUpload(context))
                    {
                        return RateLimitPartition.GetNoLimiter(string.Empty);
                    }

                    var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions>>().Value;
                    var site = SiteCacheKey.For(context.RequestServices.GetRequiredService<ISiteContext>(), PhotoUpload).Value;
                    return RateLimitPartition.GetConcurrencyLimiter(site, _ => AtOnce(limits.PhotoUploadsAtOncePerSite));
                }));

            options.OnRejected = (context, _) => RefuseAsync(context.HttpContext, context.Lease);
        });
        services.AddSingleton<SiteLookupLimiter>();
        return services;
    }

    /// <summary>
    /// Counts every signed-in request to a route that names a site, per account, before the site policy looks the caller's
    /// membership up (PP2.14). Registered between authentication, which names the account, and authorization, which makes
    /// the lookup. An anonymous caller makes none - the policy leaves it to the 401 - so it is not counted here.
    /// </summary>
    public static IApplicationBuilder UseSiteLookupLimit(this IApplicationBuilder app)
    {
        var limiter = app.ApplicationServices.GetRequiredService<SiteLookupLimiter>();
        return app.Use(async (context, next) =>
        {
            if (!context.Request.RouteValues.ContainsKey(SiteAuthorization.SlugRouteValue)
                || !context.User.TryGetAccountId(out var account))
            {
                await next(context);
                return;
            }

            using var lease = await limiter.AcquireAsync(account.ToString(), context.RequestAborted);
            if (lease.IsAcquired)
            {
                await next(context);
                return;
            }

            await RefuseAsync(context, lease);
        });
    }

    private static async ValueTask RefuseAsync(HttpContext context, RateLimitLease lease)
    {
        var response = context.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        // A window says when it opens again; a limit on how many run at once cannot (PP6.2's uploads), so it says a few
        // seconds - every 429 carries one (api-contract.md).
        var hasWindow = lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter);
        response.Headers.RetryAfter = hasWindow
            ? ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture)
            : "5";

        // Through Results.Problem, as RequestLimits writes its 413: the problem details service writes nothing for an Accept
        // that names neither JSON nor */*, and a refusal is still owed its problem document (api-contract.md; PP2.14). A limit on
        // how many run at once is no window the caller used up - the server's own (PP6.8) is nobody's doing - so its words say
        // only to try again shortly; the code is the same, since what to do is the same: come back after Retry-After.
        await Results.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: hasWindow ? ApiProblems.TitleFor(StatusCodes.Status429TooManyRequests) : BusyTitle,
            extensions: new Dictionary<string, object?> { ["code"] = ApiProblems.CodeFor(StatusCodes.Status429TooManyRequests) })
            .ExecuteAsync(context);
    }

    /// <summary>The per-account window behind <see cref="UseSiteLookupLimit"/>, one for the host's lifetime.</summary>
    internal sealed class SiteLookupLimiter(Microsoft.Extensions.Options.IOptions<ApiRateLimitOptions> options) : IDisposable
    {
        private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(
            account => RateLimitPartition.GetFixedWindowLimiter(account, _ => PerMinute(options.Value.SiteLookupsPerAccountPerMinute)));

        public ValueTask<RateLimitLease> AcquireAsync(string account, CancellationToken cancellationToken) =>
            _limiter.AcquireAsync(account, 1, cancellationToken);

        public void Dispose() => _limiter.Dispose();
    }

    /// <summary>Whether the request is routed to the photo upload, the one route on the <see cref="PhotoUpload"/> allowance.</summary>
    private static bool IsPhotoUpload(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == PhotoUpload;

    private static string AccountKey(HttpContext context) =>
        context.User.TryGetAccountId(out var account) ? account.ToString() : "anonymous";

    private static ConcurrencyLimiterOptions AtOnce(int permits) => new()
    {
        PermitLimit = permits,
        QueueLimit = 0,
    };

    private static FixedWindowRateLimiterOptions PerMinute(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };

    private static FixedWindowRateLimiterOptions PerHour(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromHours(1),
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}
