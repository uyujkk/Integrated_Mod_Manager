using System.Net;
using System.Text;
using IntegratedModManager.Core.Endfield;
using IntegratedModManager.Core.Online;

namespace IntegratedModManager.Core.Tests;

public sealed class CharacterCatalogClientTests
{
    private static readonly WikiCatalogDescriptor Genshin = CharacterCatalogClient.Describe("https://baike.mihoyo.com/ys/obc/channel/map/189/25")!;

    // Answers each request with the body of the first route whose key the URL contains.
    private static (HttpClient Client, List<HttpRequestMessage> Requests) Client(params (string UrlPart, string Body)[] routes)
    {
        var requests = new List<HttpRequestMessage>();
        var client = new HttpClient(new Handler(request =>
        {
            requests.Add(request);
            string url = request.RequestUri!.ToString();
            (string _, string body) = routes.FirstOrDefault(route => url.Contains(route.UrlPart, StringComparison.Ordinal));
            return body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }));
        return (client, requests);
    }

    [Theory]
    [InlineData("https://baike.mihoyo.com/zzz/wiki/channel/map/2/43", "zzz_wiki", 43, "zzz")]
    [InlineData("https://baike.mihoyo.com/ys/obc/channel/map/189/25?visit_device=pc", "ys_obc", 25, "genshin")]
    [InlineData("https://bbs.mihoyo.com/sr/wiki/channel/map/17/18", "sr_wiki", 18, "hsr")]
    public void Describe_RecognisesTheMiHoYoWikis(string url, string appSn, int channel, string hoYoWikiApp)
    {
        WikiCatalogDescriptor descriptor = CharacterCatalogClient.Describe(url)!;

        Assert.Equal((appSn, channel, hoYoWikiApp), (descriptor.AppSn, descriptor.ChannelId, descriptor.HoYoWikiApp));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("https://wiki.skland.com/endfield")]
    public void Describe_ReturnsNullForOtherLinks(string? url) => Assert.Null(CharacterCatalogClient.Describe(url));

    [Theory]
    [InlineData(null, "ys_obc")]
    [InlineData("", "ys_obc")]
    [InlineData("https://example.com/my-notes", "ys_obc")]
    [InlineData("https://bbs.mihoyo.com/sr/wiki/channel/map/17/18", "sr_wiki")]
    public void Describe_FallsBackToTheGameWikiOnlyWithoutAWikiOfItsOwn(string? repositoryWiki, string expected)
        => Assert.Equal(expected, CharacterCatalogClient.Describe(repositoryWiki, "https://baike.mihoyo.com/ys/obc/channel/map/189/25")!.AppSn);

    [Fact]
    public void Describe_HasNoCatalogWithoutEitherWiki() => Assert.Null(CharacterCatalogClient.Describe(null, null));

    [Fact]
    public async Task WithRetry_TriesAgainAfterAStalledRequest()
    {
        int attempts = 0;
        var retried = new List<Exception>();

        int result = await CharacterCatalogClient.WithRetryAsync(async token =>
        {
            if (++attempts == 1) await Task.Delay(Timeout.Infinite, token);
            return 42;
        }, TimeSpan.FromMilliseconds(50), retried.Add);

        Assert.Equal((42, 2), (result, attempts));
        Assert.IsAssignableFrom<OperationCanceledException>(Assert.Single(retried));
    }

    [Fact]
    public async Task WithRetry_TriesAgainAfterANetworkErrorAndThenGivesUp()
    {
        int attempts = 0;

        await Assert.ThrowsAsync<HttpRequestException>(() => CharacterCatalogClient.WithRetryAsync<int>(_ =>
        {
            attempts++;
            throw new HttpRequestException("offline");
        }, TimeSpan.FromSeconds(5)));

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task WithRetry_DoesNotRetryWhenTheCallerCancelsOrOnOtherErrors()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        int attempts = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CharacterCatalogClient.WithRetryAsync<int>(token =>
        {
            attempts++;
            token.ThrowIfCancellationRequested();
            return Task.FromResult(1);
        }, TimeSpan.FromSeconds(5), cancellationToken: cancelled.Token));
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => CharacterCatalogClient.WithRetryAsync<int>(_ =>
        {
            attempts++;
            throw new System.Text.Json.JsonException("bad data");
        }, TimeSpan.FromSeconds(5)));

        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task FetchWikiCharacters_ReadsTheCharacterChannelInOrder()
    {
        var (client, requests) = Client(("content/list", """
            { "data": { "list": [
                { "id": 5, "list": [ { "title": "Not a character" } ] },
                { "id": 25, "list": [
                    { "title": "胡桃", "alias_name": "Hu Tao", "icon": "https://img/hutao.png", "content_id": 77 },
                    { "title": " 胡桃 " },
                    { "title": "" },
                    { "title": "钟离", "content_id": 0 } ] } ] } }
            """));

        List<OnlineCharacterOption> characters = await CharacterCatalogClient.FetchWikiCharactersAsync(client, Genshin, "https://fallback");

        Assert.Equal(["胡桃", "钟离"], characters.Select(character => character.Key));
        Assert.Equal([0, 1], characters.Select(character => character.WikiOrder));
        Assert.All(characters, character => Assert.True(character.IsWikiCharacter));
        Assert.Equal("https://img/hutao.png", characters[0].AvatarUrl);
        Assert.Equal("https://baike.mihoyo.com/ys/obc/content/77/detail?bbs_presentation_style=no_header&visit_device=pc", characters[0].WikiUrl);
        Assert.Equal("https://fallback", characters[1].WikiUrl);
        Assert.Contains("Hu Tao", characters[0].Aliases);
        Assert.Contains("app_sn=ys_obc&channel_id=25", Assert.Single(requests).RequestUri!.Query);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "data": { "list": [ { "id": 3, "list": [] } ] } }""")]
    public async Task FetchWikiCharacters_ToleratesMissingChannels(string body)
    {
        var (client, _) = Client(("content/list", body));

        Assert.Empty(await CharacterCatalogClient.FetchWikiCharactersAsync(client, Genshin, null));
    }

    [Fact]
    public async Task FetchGameBananaCharacters_ReadsFlatCategories()
    {
        var (client, requests) = Client(("Mod/Categories", """
            [ { "_idRow": 101, "_sName": "Hu Tao", "_sIconUrl": "https://img/a.png" },
              { "_sName": "From URL", "_sUrl": "https://gamebanana.com/mods/cats/202" },
              { "_idRow": 101, "_sName": "Duplicate" },
              { "_sName": "No id" } ]
            """));

        List<OnlineCharacterOption> characters = await CharacterCatalogClient.FetchGameBananaCharactersAsync(client, "18140");

        Assert.Equal([("Hu Tao", "101"), ("From URL", "202")], characters.Select(character => (character.Key, character.CategoryId)));
        Assert.Equal("https://img/a.png", characters[0].AvatarUrl);
        Assert.Contains("_idCategoryRow=18140", Assert.Single(requests).RequestUri!.Query);
    }

    [Fact]
    public async Task FetchGameBananaCharacters_ReadsEachGroupOfNestedCategories()
    {
        var (client, requests) = Client(
            ("ModCategory/7/SubCategories", """[ { "_idRow": 71, "_sName": "Pyro one" } ]"""),
            ("ModCategory/8/SubCategories", """[ { "_idRow": 81, "_sName": "Hydro one" }, { "_idRow": 71, "_sName": "Again" } ]"""),
            ("Mod/Categories", """[ { "_idRow": 7, "_sName": "Pyro", "_nCategoryCount": 1 }, { "_idRow": 8, "_sName": "Hydro", "_nCategoryCount": 2 }, { "_idRow": 9, "_sName": "Empty" } ]"""));

        List<OnlineCharacterOption> characters = await CharacterCatalogClient.FetchGameBananaCharactersAsync(client, "1");

        Assert.Equal(["71", "81"], characters.Select(character => character.CategoryId));
        Assert.Equal(3, requests.Count);
    }

    [Fact]
    public async Task FetchGameBananaCharacters_ReadsAFamilyGroupAmongMostlyFlatCharacters()
    {
        // Zenless Zone Zero since 2026-11: 66 characters and one group of three ("Sunbringer").
        var (client, requests) = Client(
            ("ModCategory/4/SubCategories", """[ { "_sName": "Eldreda", "_sUrl": "https://gamebanana.com/mods/cats/41" }, { "_sName": "Lindverne", "_sUrl": "https://gamebanana.com/mods/cats/42" } ]"""),
            ("Mod/Categories", """[ { "_idRow": 1, "_sName": "Anby" }, { "_idRow": 2, "_sName": "Belle" }, { "_idRow": 3, "_sName": "Corin" }, { "_idRow": 4, "_sName": "Sunbringer", "_nCategoryCount": 2 } ]"""));

        List<OnlineCharacterOption> characters = await CharacterCatalogClient.FetchGameBananaCharactersAsync(client, "30305");

        Assert.Equal(["Anby", "Belle", "Corin", "Eldreda", "Lindverne"], characters.Select(character => character.Key));
        Assert.Equal(["1", "2", "3", "41", "42"], characters.Select(character => character.CategoryId));
        Assert.Equal(2, requests.Count);
    }

    [Fact]
    public async Task FetchGameBananaCharacters_FailsOnAnErrorStatus()
    {
        var (client, _) = Client();

        await Assert.ThrowsAsync<HttpRequestException>(() => CharacterCatalogClient.FetchGameBananaCharactersAsync(client, "1"));
    }

    [Fact]
    public async Task FetchHoYoWikiNames_PagesUntilTheTotalAndSendsTheLanguage()
    {
        int page = 0;
        var requests = new List<HttpRequestMessage>();
        var client = new HttpClient(new Handler(request =>
        {
            requests.Add(request);
            page++;
            string items = string.Join(",", Enumerable.Range(0, page == 1 ? 50 : 2).Select(index => $$"""{ "entry_page_id": "{{page}}-{{index}}", "name": "Name {{page}}-{{index}}" }"""));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{ "data": { "total": "52", "list": [ {{items}} ] } }""") };
        }));

        List<HoYoWikiLocalizedCharacter> names = await CharacterCatalogClient.FetchHoYoWikiNamesAsync(client, Genshin, "en-us");

        Assert.Equal(52, names.Count);
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("en-us", Assert.Single(request.Headers.GetValues("x-rpc-language")));
            Assert.Equal("genshin", Assert.Single(request.Headers.GetValues("x-rpc-wiki_app")));
        });
    }

    [Fact]
    public async Task FetchHoYoWikiNames_StopsOnAShortPageWithoutATotal()
    {
        var (client, requests) = Client(("get_entry_page_list", """{ "data": { "list": [ { "entry_page_id": "1", "name": "A" }, { "entry_page_id": "1", "name": "A again" } ] } }"""));

        List<HoYoWikiLocalizedCharacter> names = await CharacterCatalogClient.FetchHoYoWikiNamesAsync(client, Genshin, "zh-cn");

        Assert.Equal("A", Assert.Single(names).Name);
        Assert.Single(requests);
    }

    [Fact]
    public void ApplyEnglishNames_PairsLanguagesByEntryAndMatchesAnyName()
    {
        var hutao = new OnlineCharacterOption { Key = "胡桃", DisplayNameZh = "胡桃", DisplayNameEn = "胡桃", Aliases = ["胡桃"] };
        var zhongli = new OnlineCharacterOption { Key = "zl", DisplayNameZh = "zl", DisplayNameEn = "zl", Aliases = ["钟离"] };
        var unknown = new OnlineCharacterOption { Key = "无名", DisplayNameZh = "无名", DisplayNameEn = "无名", Aliases = ["无名"] };

        CharacterCatalogClient.ApplyEnglishNames([hutao, zhongli, unknown],
            [new("1", "胡桃"), new("2", "钟离"), new("3", "没有英文")],
            [new("1", " Hu Tao "), new("2", "Zhongli")]);

        Assert.Equal(("Hu Tao", "Zhongli", "无名"), (hutao.DisplayNameEn, zhongli.DisplayNameEn, unknown.DisplayNameEn));
        Assert.Contains("Hu Tao", hutao.Aliases);
        Assert.Equal(["无名"], unknown.Aliases);
    }

    [Fact]
    public void CarryOverCachedMetadata_PreservesEnglishNamesAliasesCategoryIdsAndAvatars()
    {
        var freshFurina = new OnlineCharacterOption
        {
            Key = "芙宁娜",
            DisplayNameZh = "芙宁娜",
            DisplayNameEn = "芙宁娜",
            Aliases = ["芙宁娜"],
            IsWikiCharacter = true
        };
        var freshBrandNew = new OnlineCharacterOption
        {
            Key = "新角色",
            DisplayNameZh = "新角色",
            DisplayNameEn = "新角色",
            Aliases = ["新角色"],
            IsWikiCharacter = true
        };
        var cachedFurina = new OnlineCharacterOption
        {
            Key = "芙宁娜",
            DisplayNameZh = "芙宁娜",
            DisplayNameEn = "Furina",
            CategoryId = "27700",
            AvatarUrl = "https://img/furina.png",
            Aliases = ["芙宁娜", "Furina", "Focalors"],
            IsWikiCharacter = true
        };
        var cachedNonWiki = new OnlineCharacterOption
        {
            Key = "Paimon",
            DisplayNameZh = "Paimon",
            DisplayNameEn = "Paimon",
            CategoryId = "20975",
            IsWikiCharacter = false
        };

        CharacterCatalogClient.CarryOverCachedMetadata([freshFurina, freshBrandNew], [cachedFurina, cachedNonWiki]);

        Assert.Equal("Furina", freshFurina.DisplayNameEn);
        Assert.Empty(freshFurina.CategoryId);
        Assert.Equal("https://img/furina.png", freshFurina.AvatarUrl);
        Assert.Contains("Furina", freshFurina.Aliases);
        // Cached category-derived aliases are not copied on a normal refresh so cleared manual mappings stay cleared.
        Assert.DoesNotContain("Focalors", freshFurina.Aliases);
        Assert.Equal("新角色", freshBrandNew.DisplayNameEn);
        Assert.Empty(freshBrandNew.CategoryId);

        // When a GameBanana category refresh fails, preserveCategoryIds keeps cached ids and aliases.
        CharacterCatalogClient.CarryOverCachedMetadata([freshFurina, freshBrandNew], [cachedFurina, cachedNonWiki], preserveCategoryIds: true);
        Assert.Equal("27700", freshFurina.CategoryId);
        Assert.Contains("Focalors", freshFurina.Aliases);

        // Null cache is a safe no-op.
        CharacterCatalogClient.CarryOverCachedMetadata([freshBrandNew], null);
    }

    private static readonly EndfieldCharacterInfo[] BuiltInOperators =
    [
        new("Endministrator (M)", "管理员 (男)", "901", "https://img/m.png", "Endmin M"),
        new("Endministrator (F)", "管理员 (女)", "902", "https://img/f.png"),
        new("Perlica", "佩丽卡", "903", "https://img/perlica.png", "Perl")
    ];

    [Fact]
    public void EndfieldOperators_CompletesTheOfficialListFromTheBuiltInOne()
    {
        List<OnlineCharacterOption> characters = CharacterCatalogClient.EndfieldOperators(
        [
            new("endmin", "管理员", "Endministrator", "", 1),
            new("endmin", "管理员", "Endministrator", "https://site/f.png", 2),
            new("perlica", "佩丽卡", "Perlica", "https://site/perlica.png", 3),
            new("newcomer", "新人", "Newcomer", "https://site/new.png", 4)
        ], BuiltInOperators, "https://wiki.skland.com/endfield");

        Assert.Equal(["Endministrator (M)", "Endministrator (F)", "Perlica", "Newcomer"], characters.Select(character => character.Key));
        Assert.Equal(["管理员 (男)", "管理员 (女)", "佩丽卡", "新人"], characters.Select(character => character.DisplayNameZh));
        Assert.Equal(["901", "902", "903", ""], characters.Select(character => character.CategoryId));
        // The site's own image wins; the built-in one fills a missing image.
        Assert.Equal(["https://img/m.png", "https://site/f.png", "https://site/perlica.png", "https://site/new.png"], characters.Select(character => character.AvatarUrl));
        Assert.Equal([0, 1, 2, 3], characters.Select(character => character.WikiOrder));
        Assert.All(characters, character => Assert.Equal(("https://wiki.skland.com/endfield", true), (character.WikiUrl, character.IsWikiCharacter)));
        Assert.Equal(["Endministrator (M)", "管理员 (男)", "Endministrator", "管理员", "Endmin M"], characters[0].Aliases);
        Assert.Contains("Perl", characters[2].Aliases);
    }

    [Fact]
    public void WithBuiltInEndfieldOperators_AddsTheOperatorsACachedCatalogLacks()
    {
        var male = new OnlineCharacterOption { Key = "Endministrator (M)", Aliases = ["Endministrator"], IsWikiCharacter = true, WikiOrder = 0 };
        var female = new OnlineCharacterOption { Key = "Endministrator (F)", CategoryId = "777", IsWikiCharacter = true, WikiOrder = 1 };
        // Known only from a Mod's category name, so the rail (wiki characters only) would not show it.
        var fromMods = new OnlineCharacterOption { Key = "Perl", CategoryId = "555", Aliases = ["Perl"] };
        var other = new OnlineCharacterOption { Key = "Somebody", CategoryId = "556", Aliases = ["Somebody"] };

        List<OnlineCharacterOption> characters = CharacterCatalogClient.WithBuiltInEndfieldOperators(
            [male, female, fromMods, other], BuiltInOperators, "https://wiki");

        Assert.Equal(["Endministrator (M)", "Endministrator (F)", "Somebody", "Perlica"], characters.Select(character => character.Key));
        // A missing category comes from the built-in list; one the catalog has stays.
        Assert.Equal(("901", "777"), (male.CategoryId, female.CategoryId));
        OnlineCharacterOption perlica = characters[^1];
        Assert.Equal(("佩丽卡", "903", "https://img/perlica.png", "https://wiki", true), (perlica.DisplayNameZh, perlica.CategoryId, perlica.AvatarUrl, perlica.WikiUrl, perlica.IsWikiCharacter));
        // Ahead of the cached operators once sorted: the built-in list is newest first.
        Assert.Equal(-1, perlica.WikiOrder);
        Assert.Contains("Perl", perlica.Aliases);

        // A complete catalog stays as it is.
        Assert.Equal(characters, CharacterCatalogClient.WithBuiltInEndfieldOperators(characters, BuiltInOperators, "https://wiki"));
    }

    [Fact]
    public async Task FetchEndfieldOperators_ReadsTheOperatorPage()
    {
        var (client, requests) = Client(("endfield.hypergryph.com/operator", """
            <main><div class="OperatorItem_operatorItem__a"><div class="OperatorItem_image__b" data-key="perlica" style="background-image:url(https://cdn/p.png)"></div><div class="OperatorItem_contentBlock__c"><span class="OperatorItem_nameText__d">佩丽卡</span><div class="OperatorItem_codename__e">// Perlica</div><div class="OperatorItem_index__f">01<!-- --> / <!-- -->01</div></div></div></main>
            """));

        List<OnlineCharacterOption> characters = await CharacterCatalogClient.FetchEndfieldOperatorsAsync(client, BuiltInOperators, "https://wiki");

        Assert.Equal(("Perlica", "903"), (Assert.Single(characters).Key, characters[0].CategoryId));
        Assert.Equal(CharacterCatalogClient.EndfieldOperatorCatalogUrl, Assert.Single(requests).RequestUri!.ToString());
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
    }
}
