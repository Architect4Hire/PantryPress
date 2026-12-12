using PantryPress.Domain.Modules.Recipes.Contracts;
using PantryPress.Domain.Modules.Rendering.Contracts.PageData;

namespace PantryPress.ContractTypes;

/// <summary>
/// Whole page-data documents, at least one of every route kind (PP7.2b), for the contract's round-trip tests and for the site,
/// whose TypeScript must accept each exactly as .NET writes it (<c>page-data.examples.ts</c>, checked by the compiler).
/// Between them they take each nullable value both present and absent, both of a line's reasons for being shown as written,
/// a custom size and a recipe that offers none, so a round trip exercises each branch of the contract. The words and numbers are plausible, not authoritative: the theme's
/// values are PP7.4's and PP11's to settle, the image addresses O-04's, which custom servings a card offers PP7.11's, and
/// the recipe's amounts the scaler's and converter's golden tables'.
/// </summary>
public static class PageDataExamples
{
    private const string Origin = "https://apple-pie.pantrypress.app";

    /// <summary>Every example, by the name the site's examples file gives it, in route-kind order.</summary>
    public static IReadOnlyList<(string Name, PageDataDocument Document)> All { get; } =
    [
        ("post", Document(Post())),
        ("postWithoutRecipe", Document(Note(), logo: Logo())),
        ("print", Document(Print())),
        ("home", Document(Home(), logo: Logo())),
        ("category", Document(Category())),
        ("tag", Document(Tag())),
        ("archive", Document(Archive())),
        ("page", Document(About())),
        ("search", Document(Search())),
        ("error", Document(NotFound())),
    ];

    private static PageDataDocument Document(PageData page, Image? logo = null) =>
        new(PageDataSchema.Version, Site(logo), page);

    private static SiteData Site(Image? logo) => new(
        Name: "Apple Pie Kitchen",
        Tagline: logo is null ? "Bakes for every season." : null,
        Origin: Origin,
        Locale: "en-US",
        Theme: new ThemeData(
            Attributes: Map(
                ("data-mode", "auto"),
                ("data-theme-name", "market"),
                ("data-fonts", "theme"),
                ("data-header", "split"),
                ("data-layout", "right")),
            Classes: logo is null ? [] : ["dropcap"],
            Tokens: new ThemeTokens(
                Light: Map(
                    ("--L-bg", "#fffdf8"), ("--L-surface", "#f7f1e6"), ("--L-ink", "#231f1a"), ("--L-muted", "#6b6259"),
                    ("--L-line", "#e6dfd3"), ("--L-accent", "#b5452a"), ("--L-accent-ink", "#ffffff"),
                    ("--L-accent-text", "#b5452a"), ("--L-hl", "#f2c14e"), ("--L-hl-ink", "#2a1d05")),
                Dark: Map(
                    ("--D-bg", "#1b1712"), ("--D-surface", "#26201a"), ("--D-ink", "#f3ede4"), ("--D-muted", "#b8ad9f"),
                    ("--D-line", "#3a332b"), ("--D-accent", "#e0795c"), ("--D-accent-ink", "#1b1712"),
                    ("--D-accent-text", "#f0a089"), ("--D-hl", "#f2c14e"), ("--D-hl-ink", "#2a1d05")),
                Shared: Map(
                    ("--f-display", "'Bricolage Grotesque', system-ui, sans-serif"), ("--f-body", "Literata, Georgia, serif"),
                    ("--display-weight", "700"), ("--display-track", "-0.01em"), ("--base", "17px"), ("--hscale", "1"),
                    ("--r", "10px"), ("--img-r", "10px"), ("--measure", "720px"))),
            Fonts:
            [
                new ThemeFont("Bricolage Grotesque", "700", "normal", "/fonts/bricolage-grotesque-700.woff2"),
                new ThemeFont("Literata", "400 700", "normal", "/fonts/literata-variable.woff2"),
            ]),
        Logo: logo,
        Navigation: new SiteNavigation(
            Header: [new Link("Recipes", "/archive/"), new Link("About", "/about/")],
            Footer: [new Link("Privacy", "/privacy/"), new Link("Contact", "/contact/")]),
        MadeWithPantryPress: logo is null);

    private static PostPage Post() => new(
        Head: new Head(
            Title: "Lemon tart with a crisp shell",
            Description: "How to make a sharp, silky lemon tart.",
            CanonicalUrl: $"{Origin}/lemon-tart/",
            Robots: PageRobots.Index,
            OpenGraph: new OpenGraph(
                "Lemon tart with a crisp shell", "How to make a sharp, silky lemon tart.", $"{Origin}/lemon-tart/", TartPhoto()),
            JsonLd: null),
        Breadcrumbs: [new Link("Home", "/"), new Link("Desserts", "/category/desserts/")],
        Title: "Lemon tart",
        Excerpt: "A sharp, silky tart with a crisp shell.",
        Byline: "Robin Baker",
        Published: new DateText("2026-12-01T14:00:00Z", "December 1, 2026"),
        Updated: new DateText("2026-12-08T09:30:00Z", "December 8, 2026"),
        FeaturedImage: TartPhoto(),
        Categories: [new Link("Desserts", "/category/desserts/")],
        Tags: [new Link("citrus", "/tag/citrus/"), new Link("make ahead", "/tag/make-ahead/")],
        JumpToRecipe: "recipe-1",
        Body:
        [
            new HtmlSegment(
                "<p>This tart is all about <strong>contrast</strong>: a crisp, buttery shell and a filling sharp enough to "
                + "make you blink.</p><h2 id=\"the-shell\">The shell</h2><p>Keep everything cold.</p>"),
            new RecipeCardSegment(TartCard()),
            new HtmlSegment("<aside class=\"tip\"><p><strong>Tip</strong></p><p>Make the shell a day ahead and keep it wrapped.</p></aside>"),
        ]);

    // A post with no card, no image, no byline, never updated, and no head extras.
    private static PostPage Note() => new(
        Head: new Head("Kitchen notes: December", null, $"{Origin}/kitchen-notes-december/", PageRobots.Index, null, null),
        Breadcrumbs: [new Link("Home", "/")],
        Title: "Kitchen notes: December",
        Excerpt: null,
        Byline: null,
        Published: new DateText("2026-12-10T08:00:00Z", "December 10, 2026"),
        Updated: null,
        FeaturedImage: null,
        Categories: [],
        Tags: [],
        JumpToRecipe: null,
        Body: [new HtmlSegment("<p>What I baked this month, and what I would change.</p>")]);

    private static PrintPage Print() => new(
        Head: new Head("Plum crumble (print)", null, $"{Origin}/plum-crumble/", PageRobots.Noindex, null, null),
        Card: CrumbleCard(),
        PostTitle: "Plum crumble",
        PostUrl: $"{Origin}/plum-crumble/");

    private static HomePage Home() => new(
        Head: new Head("Apple Pie Kitchen", "Bakes for every season.", $"{Origin}/", PageRobots.Index, null, null),
        Sections:
        [
            new PostListSection(
                Heading: "Latest recipes",
                Posts: [TartSummary(), new PostSummary("Plum crumble", "/plum-crumble/", null, null, new DateText("2026-11-20T10:00:00Z", "November 20, 2026"))],
                More: new Link("All recipes", "/archive/")),
            new PostListSection(Heading: null, Posts: [TartSummary()], More: null),
        ]);

    private static CategoryPage Category() => new(
        Head: new Head("Desserts", "Every dessert on Apple Pie Kitchen.", $"{Origin}/category/desserts/", PageRobots.Index, null, null),
        Breadcrumbs: [new Link("Home", "/")],
        Name: "Desserts",
        Posts: [TartSummary()],
        Pagination: new Pagination(1, 1, null, null));

    private static TagPage Tag() => new(
        Head: new Head("citrus", null, $"{Origin}/tag/citrus/", PageRobots.Index, null, null),
        Breadcrumbs: [new Link("Home", "/")],
        Name: "citrus",
        Posts: [TartSummary()],
        Pagination: new Pagination(1, 1, null, null));

    private static ArchivePage Archive() => new(
        Head: new Head("All recipes, page 2", null, $"{Origin}/archive/page/2/", PageRobots.Index, null, null),
        Breadcrumbs: [new Link("Home", "/")],
        Heading: "All recipes",
        Posts: [TartSummary()],
        Pagination: new Pagination(2, 3, "/archive/", "/archive/page/3/"));

    private static SitePage About() => new(
        Head: new Head("About", "Who bakes here, and why.", $"{Origin}/about/", PageRobots.Index, null, null),
        Breadcrumbs: [new Link("Home", "/")],
        Title: "About",
        Body: [new PageHtmlSegment("<p>I'm Robin. I bake on Sundays and write it all down.</p>")]);

    private static SearchPage Search() => new(
        Head: new Head("Search", null, $"{Origin}/search/", PageRobots.Noindex, null, null),
        IndexHref: "/search-index.3f2a9c41.json");

    private static ErrorPage NotFound() => new(
        Head: new Head("Page not found", null, null, PageRobots.Noindex, null, null),
        Reason: ErrorReason.NotFound,
        Title: "We couldn't find that page",
        Message: "It may have moved. Try the home page, or search for a recipe.");

    private static PostSummary TartSummary() => new(
        "Lemon tart", "/lemon-tart/", "A sharp, silky tart with a crisp shell.", TartPhoto(),
        new DateText("2026-12-01T14:00:00Z", "December 1, 2026"));

    private static Image TartPhoto() => Photo("9c41d2e7", "A slice of lemon tart on a blue plate", 1600, 1067, [320, 640, 960, 1280, 1600]);

    private static Image Logo() => Photo("5be0a113", string.Empty, 480, 160, [240, 480]);

    private static Image Photo(string folder, string alt, int width, int height, int[] widths)
    {
        string Srcset(string extension) => string.Join(", ", widths.Select(w => $"/media/{folder}/{w}.{extension} {w}w"));
        return new Image(
            Alt: alt,
            Width: width,
            Height: height,
            Src: $"/media/{folder}/{widths[^1]}.jpg",
            Sources:
            [
                new ImageSource(ImageFormat.Avif, Srcset("avif")),
                new ImageSource(ImageFormat.Webp, Srcset("webp")),
                new ImageSource(ImageFormat.Jpeg, Srcset("jpg")),
            ]);
    }

    // The tart at each fixed size and at 12 servings, as written (US measures already), in US, and in metric. The zest line
    // is one the parser could not read, so every variant shows it as written.
    private static RecipeCard TartCard()
    {
        (string Value, string Text, int? Servings, string Yield, bool Rounded)[] sizes =
        [
            ("1/2", "½×", null, "4 servings", false), ("1", "1×", null, "8 servings", false),
            ("2", "2×", null, "16 servings", false), ("3", "3×", null, "24 servings", false),
            ("3/2", "12 servings", 12, "12 servings", false),
        ];
        string[][] flour = [["⅝ cup", "75 g"], ["1 ¼ cups", "150 g"], ["2 ½ cups", "300 g"], ["3 ¾ cups", "450 g"], ["1 ⅞ cups", "225 g"]];
        string[][] butter = [["¼ cup", "55 g"], ["½ cup", "115 g"], ["1 cup", "225 g"], ["1 ½ cups", "340 g"], ["¾ cup", "170 g"]];
        string[][] juice = [["½ cup", "120 ml"], ["1 cup", "240 ml"], ["2 cups", "475 ml"], ["3 cups", "710 ml"], ["1 ½ cups", "355 ml"]];

        var variants = new List<CardVariant>();
        foreach (var units in new[] { CardUnits.AsWritten, CardUnits.Us, CardUnits.Metric })
        {
            for (var size = 0; size < sizes.Length; size++)
            {
                var metric = units == CardUnits.Metric;
                var column = metric ? 1 : 0;
                variants.Add(new CardVariant(
                    new CardFactor(sizes[size].Value, sizes[size].Text),
                    sizes[size].Servings,
                    units,
                    new CardYield(sizes[size].Yield, sizes[size].Rounded),
                    [
                        new CardIngredientGroup("Shell",
                        [
                            new CardIngredientLine($"{flour[size][column]} all-purpose flour", null, IsRounded: metric, IsConverted: metric),
                            new CardIngredientLine($"{butter[size][column]} cold butter, cubed", null, IsRounded: metric, IsConverted: metric),
                        ]),
                        new CardIngredientGroup("Filling",
                        [
                            new CardIngredientLine($"{juice[size][column]} lemon juice", null, IsRounded: metric, IsConverted: metric),
                            new CardIngredientLine("zest of 2 lemons", UnscaledReason.Unparsed, IsRounded: false, IsConverted: false),
                        ]),
                    ]));
            }
        }

        CardSteps Steps(CardUnits units, string shell, string tart) => new(units,
        [
            new CardStepGroup(null,
            [
                new CardStep("Rub the butter into the flour, add a little ice water, and chill the dough for 30 minutes.", false),
                new CardStep($"Line the pan and bake the shell at {shell} for 15 minutes.", units == CardUnits.Metric),
                new CardStep($"Whisk the filling, pour it in, and bake at {tart} until just set, about 25 minutes.", units == CardUnits.Metric),
            ]),
        ]);

        return new RecipeCard(
            Anchor: "recipe-1",
            PrintHref: "/lemon-tart/print/",
            Title: "Lemon tart",
            Summary: "Bright and silky, with a shell that stays crisp.",
            Image: TartPhoto(),
            Author: "Robin Baker",
            Times: new CardTimes(
                Prep: new Duration("PT30M", "30 min"),
                Cook: new Duration("PT40M", "40 min"),
                Additional: new CardAdditionalTime("Chill", new Duration("PT2H", "2 hr")),
                Total: new Duration("PT3H10M", "3 hr 10 min")),
            OffersServings: true,
            DefaultVariant: 1,
            Variants: variants,
            Steps:
            [
                Steps(CardUnits.AsWritten, "375°F", "325°F"),
                Steps(CardUnits.Us, "375°F", "325°F"),
                Steps(CardUnits.Metric, "190°C", "165°C"),
            ],
            Equipment: ["9-inch tart pan", "Pie weights"],
            Notes: ["Keeps three days in the fridge."],
            Courses: ["Dessert"],
            Cuisines: ["French"],
            Diets: ["Vegetarian"],
            Allergens: ["Eggs", "Milk", "Wheat"],
            Nutrition: new CardNutrition("1 slice",
            [
                new CardNutritionFact(Nutrient.Calories, "320", "kcal"),
                new CardNutritionFact(Nutrient.Fat, "14.5", "g"),
                new CardNutritionFact(Nutrient.Sodium, "180", "mg"),
            ]),
            Video: new CardVideo(VideoHost.Youtube, "aBcDeFgHiJk"));
    }

    // A plainer card: a yield of no whole number (so no custom servings), a line with another amount in it, no times but a
    // cook time, no nutrition, no video, nothing filed.
    private static RecipeCard CrumbleCard()
    {
        (string Value, string Text, string Topping)[] sizes = [("1/2", "½×", "½ cup"), ("1", "1×", "1 cup"), ("2", "2×", "2 cups"), ("3", "3×", "3 cups")];
        var variants = new List<CardVariant>();
        foreach (var units in new[] { CardUnits.AsWritten, CardUnits.Us, CardUnits.Metric })
        {
            foreach (var size in sizes)
            {
                variants.Add(new CardVariant(
                    new CardFactor(size.Value, size.Text),
                    null,
                    units,
                    null,
                    [
                        new CardIngredientGroup(null,
                        [
                            new CardIngredientLine("1 kg (2 lb) plums, halved", UnscaledReason.OtherAmounts, false, false),
                            new CardIngredientLine($"{size.Topping} crumble topping", null, false, false),
                        ]),
                    ]));
            }
        }

        return new RecipeCard(
            Anchor: "recipe-1",
            PrintHref: "/plum-crumble/print/",
            Title: "Plum crumble",
            Summary: null,
            Image: null,
            Author: null,
            Times: new CardTimes(null, new Duration("PT45M", "45 min"), null, new Duration("PT45M", "45 min")),
            OffersServings: false,
            DefaultVariant: 1,
            Variants: variants,
            Steps:
            [
                new CardSteps(CardUnits.AsWritten, [new CardStepGroup("Bake", [new CardStep("Bake until the plums bubble.", false)])]),
                new CardSteps(CardUnits.Us, [new CardStepGroup("Bake", [new CardStep("Bake until the plums bubble.", false)])]),
                new CardSteps(CardUnits.Metric, [new CardStepGroup("Bake", [new CardStep("Bake until the plums bubble.", false)])]),
            ],
            Equipment: [],
            Notes: [],
            Courses: [],
            Cuisines: [],
            Diets: [],
            Allergens: [],
            Nutrition: null,
            Video: null);
    }

    // Filled in no particular order on purpose: PageDataJson writes every map in ordinal key order whatever order it holds.
    private static Dictionary<string, string> Map(params (string Key, string Value)[] entries) =>
        entries.ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
}
