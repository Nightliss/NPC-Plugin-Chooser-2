using System.Diagnostics;
using System.Net; // Required for WebUtility
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions; // Required for Regex\using System.IO;
// using System.Web; // Use System.Net if available
using HtmlAgilityPack;
using Mutagen.Bethesda.Plugins;
using NPC2.Core.Models;

namespace NPC2.Core.Services;

public class NpcDescriptionProvider
{
    private readonly HttpClient _httpClient;
    private readonly Settings _settings;
    private const string UserAgent = "NPC Plugin Chooser 2 (https://github.com/Piranha91/NPC-Plugin-Chooser-2; piranha9191@example.com)";

    private readonly Dictionary<FormKey, string> _overrideDescriptions = new(); // master overrides

    private static readonly HashSet<string> BaseGamePlugins = new(StringComparer.OrdinalIgnoreCase)
    {
        "Skyrim.esm", "Update.esm", "Dawnguard.esm", "HearthFires.esm", "Dragonborn.esm"
    };

    private static readonly char[] KeywordSeparators = { ' ', '-' };
    private static readonly char[] WordSeparators = { ' ', '\r', '\n' };
    private static readonly JsonSerializerOptions CaseInsensitiveJson = new() { PropertyNameCaseInsensitive = true };

    // Common articles/words to ignore when validating description
    private static readonly HashSet<string> IgnoredWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "is", "of", "in", "on", "at", "skyrim", "with", "and", "to", "who" // Added a few more
    };

    private enum WikiSite { UESP, Fandom }

    public NpcDescriptionProvider(IHttpClientFactory httpClientFactory, Settings settings)
    {
        _httpClient = httpClientFactory.CreateClient("WikiClient");
        if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0) { _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent); }
        if (_httpClient.Timeout == TimeSpan.FromSeconds(100)) { _httpClient.Timeout = TimeSpan.FromSeconds(30); }
        _settings = settings;
        Initialize();
    }

    public void Initialize()
    {
        try
        {
            string exeDir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location)!;
            string overridesDir = Path.Combine(exeDir, "DescriptionOverrides");

            bool newDir = false;
            if (!Directory.Exists(overridesDir))
            {
                Directory.CreateDirectory(overridesDir);
                newDir = true;
            }

            // If newly created or empty, seed with example file
            if (newDir || Directory.GetFiles(overridesDir).Length == 0)
            {
                string samplePath = Path.Combine(overridesDir, "ExampleOverride.json");
                var sampleDict = new Dictionary<FormKey, string>
                {
                    { FormKey.Factory("123456:ModName.esp"), "Description goes here." }
                };
                JSONhandler.SaveJSONFile<Dictionary<FormKey, string>>(sampleDict, samplePath, out _, out _);
            }

            // Load all override files into master dictionary
            _overrideDescriptions.Clear();
            foreach (string jsonPath in Directory.EnumerateFiles(overridesDir, "*.json"))
            {
                Dictionary<FormKey, string>? currentDictionary = JSONhandler.LoadJSONFile<Dictionary<FormKey, string>>(jsonPath, out _, out _);
                if (currentDictionary != null)
                {
                    foreach (KeyValuePair<FormKey, string> kvp in currentDictionary)
                    {
                        _overrideDescriptions[kvp.Key] = kvp.Value; // last file wins on duplicate
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DescProvider][Initialize] Error: {ex.Message}");
        }
    }

    public async Task<string?> GetDescriptionAsync(FormKey npcFormKey, string? displayName, string? editorId)
    {
        // 1. Check conditions
        string? overrideDescription = null;
        if (!_settings.ShowNpcDescriptions || npcFormKey.IsNull ||
            (!BaseGamePlugins.Contains(npcFormKey.ModKey.FileName) &&
             !_overrideDescriptions.TryGetValue(npcFormKey, out overrideDescription)))
        {
            return null;
        }

        if (overrideDescription is not null)
        {
            return overrideDescription; // skip API look-ups if override present
        }

        // 2. Determine base search term raw and keywords for validation
        string? searchTermRaw = !string.IsNullOrWhiteSpace(displayName) ? displayName : editorId;
        if (string.IsNullOrWhiteSpace(searchTermRaw))
        {
            return null;
        }

        searchTermRaw = searchTermRaw.Split('[')[0].Trim();
        if (string.IsNullOrWhiteSpace(searchTermRaw))
        {
            return null;
        }

        var searchKeywords = searchTermRaw.Split(KeywordSeparators, StringSplitOptions.RemoveEmptyEntries)
                                          .Where(word => !IgnoredWords.Contains(word))
                                          .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (searchKeywords.Count == 0)
        {
            Debug.WriteLine($"[DescProvider] No significant keywords found for '{searchTermRaw}'. Cannot validate.");
            return null; // Cannot validate if no keywords
        }

        var sw = Stopwatch.StartNew();
        string? finalDescription = null;

        // --- 3. Try UESP First ---
        string uespSearchTerm = $"Skyrim:{searchTermRaw}";
        string encodedUespSearchTerm = WebUtility.UrlEncode(uespSearchTerm);
        Debug.WriteLine($"[DescProvider] Attempting UESP for: \"{uespSearchTerm}\"");
        try
        {
            string? uespUrl = await SearchWikiAsync($"https://en.uesp.net/w/api.php?action=query&list=search&srsearch={encodedUespSearchTerm}&format=json&srlimit=1", "https://en.uesp.net/wiki/");
            if (!string.IsNullOrEmpty(uespUrl))
            {
                Debug.WriteLine($"[DescProvider] Found UESP URL: {uespUrl}");
                string? rawUespDesc = await FetchAndParseDescriptionAsync(uespUrl, WikiSite.UESP);
                if (ValidateDescription(rawUespDesc, searchKeywords)) // Validate before assigning
                {
                    finalDescription = rawUespDesc; // Assign if valid
                    Debug.WriteLine($"[DescProvider] Success: Valid UESP description found ({sw.ElapsedMilliseconds}ms).");
                    return finalDescription; // *** Return immediately on UESP success ***
                }
                else if (rawUespDesc != null)
                { // Description was fetched but failed validation
                    Debug.WriteLine($"[DescProvider] UESP description failed validation against keywords: {string.Join(", ", searchKeywords)}");
                }
                else
                { // Fetch/Parse failed
                    Debug.WriteLine($"[DescProvider] UESP fetch/parse yielded no description.");
                }
            }
            else { Debug.WriteLine($"[DescProvider] UESP search returned no URL for \"{uespSearchTerm}\"."); }
        }
        catch (Exception ex) { Debug.WriteLine($"[DescProvider] Error during UESP processing for \"{uespSearchTerm}\": {ex.Message}"); }

        // --- 4. Try Fandom ONLY if UESP failed ---
        if (finalDescription == null) // Check if UESP attempt was unsuccessful
        {
            sw.Restart(); // Restart timer for Fandom attempt
            string fandomSearchTerm = searchTermRaw;
            string encodedFandomSearchTerm = WebUtility.UrlEncode(fandomSearchTerm);
            Debug.WriteLine($"[DescProvider] UESP failed, Attempting Fandom for: \"{fandomSearchTerm}\"");
            try
            {
                string? fandomUrl = await SearchWikiAsync($"https://elderscrolls.fandom.com/api.php?action=query&list=search&srsearch={encodedFandomSearchTerm}&format=json&srlimit=1", "https://elderscrolls.fandom.com/wiki/");
                if (!string.IsNullOrEmpty(fandomUrl))
                {
                    Debug.WriteLine($"[DescProvider] Found Fandom URL: {fandomUrl}");
                    string? rawFandomDesc = await FetchAndParseDescriptionAsync(fandomUrl, WikiSite.Fandom);
                    if (ValidateDescription(rawFandomDesc, searchKeywords)) // Validate before assigning
                    {
                        finalDescription = rawFandomDesc; // Assign if valid
                        Debug.WriteLine($"[DescProvider] Success: Valid Fandom description found ({sw.ElapsedMilliseconds}ms).");
                        return finalDescription; // *** Return immediately on Fandom success ***
                    }
                    else if (rawFandomDesc != null)
                    { // Description was fetched but failed validation
                        Debug.WriteLine($"[DescProvider] Fandom description failed validation against keywords: {string.Join(", ", searchKeywords)}");
                    }
                    else
                    { // Fetch/Parse failed
                        Debug.WriteLine($"[DescProvider] Fandom fetch/parse yielded no description.");
                    }
                }
                else { Debug.WriteLine($"[DescProvider] Fandom search returned no URL for \"{fandomSearchTerm}\"."); }
            }
            catch (Exception ex) { Debug.WriteLine($"[DescProvider] Error during Fandom processing for \"{fandomSearchTerm}\": {ex.Message}"); }
        }

        // --- 5. Return Result ---
        sw.Stop();
        if (finalDescription != null)
        {
            // This point should theoretically not be reached if returns are immediate, but as safety.
            Debug.WriteLine($"[DescProvider] Returning description for '{searchTermRaw}'. Total time: {sw.ElapsedMilliseconds}ms");
            return finalDescription;
        }
        else
        {
            Debug.WriteLine($"[DescProvider] No valid description found for '{searchTermRaw}' after trying both sites.");
            return null;
        }
    }

    // --- ValidateDescription Method ---
    private static bool ValidateDescription(string? description, HashSet<string> keywords)
    {
        if (string.IsNullOrWhiteSpace(description) || keywords.Count == 0)
        {
            return false;
        }

        // Check if the description contains at least one significant keyword (case-insensitive)
        foreach (string keyword in keywords)
        {
            // Use OrdinalIgnoreCase for case-insensitive comparison
            if (description.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true; // Found at least one keyword
            }
        }

        // If no keyword was found
        Debug.WriteLine($"[DescProvider] Validation failed: Description '{description.Substring(0, Math.Min(description.Length, 50))}...' did not contain keywords: {string.Join(", ", keywords)}");
        return false;
    }


    // --- SearchWikiAsync remains the same ---
    private async Task<string?> SearchWikiAsync(string apiUrl, string baseWikiUrl)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            using HttpResponseMessage response = await _httpClient.SendAsync(request, cts.Token);
            response.EnsureSuccessStatusCode();

            string jsonResponse = await response.Content.ReadAsStringAsync(cts.Token);
            if (string.IsNullOrWhiteSpace(jsonResponse) || !jsonResponse.Contains("\"search\":", StringComparison.OrdinalIgnoreCase))
            {
                Debug.WriteLine($"[DescProvider][Search] Response from {apiUrl} invalid or no 'search' field.");
                return null;
            }

            MediaWikiQueryResult? searchResult = JsonSerializer.Deserialize<MediaWikiQueryResult>(jsonResponse, CaseInsensitiveJson);
            if (searchResult?.Query?.Search == null || searchResult.Query.Search.Count == 0)
            {
                Debug.WriteLine($"[DescProvider][Search] JSON parsed but 'search' array is null or empty from {apiUrl}");
                return null;
            }

            SearchItem? firstHit = searchResult.Query.Search.FirstOrDefault();
            if (firstHit != null && !string.IsNullOrWhiteSpace(firstHit.Title))
            {
                // MediaWiki titles often need spaces replaced with underscores for URLs
                return baseWikiUrl + firstHit.Title.Replace(' ', '_');
            }
            else { Debug.WriteLine($"[DescProvider][Search] No valid title found in first search result from {apiUrl}"); }
        }
        catch (HttpRequestException ex) { Debug.WriteLine($"[DescProvider][Search] HTTP Error: {apiUrl} - {ex.StatusCode} {ex.Message}"); }
        catch (TaskCanceledException ex) { Debug.WriteLine($"[DescProvider][Search] Timeout: {apiUrl} - {ex.Message}"); }
        catch (JsonException ex) { Debug.WriteLine($"[DescProvider][Search] JSON Error: {apiUrl} - {ex.Message}"); }
        catch (Exception ex) { Debug.WriteLine($"[DescProvider][Search] Unexpected Error: {apiUrl} - {ex.Message}"); }
        return null;
    }

    // --- FetchAndParseDescriptionAsync remains the same (extracts first sentence) ---
    private async Task<string?> FetchAndParseDescriptionAsync(string pageUrl, WikiSite site)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var request = new HttpRequestMessage(HttpMethod.Get, pageUrl);
            using HttpResponseMessage response = await _httpClient.SendAsync(request, cts.Token);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                Debug.WriteLine($"[DescProvider][Parse] Page not found (404): {pageUrl}");
                return null;
            }
            response.EnsureSuccessStatusCode();

            string htmlContent = await response.Content.ReadAsStringAsync(cts.Token);
            if (string.IsNullOrWhiteSpace(htmlContent))
            {
                Debug.WriteLine($"[DescProvider][Parse] Empty HTML content received from {pageUrl}");
                return null;
            }

            var htmlDoc = new HtmlDocument();
            htmlDoc.LoadHtml(htmlContent);
            string? rawDescription = null;

            // --- Extraction Logic ---
            if (site == WikiSite.Fandom)
            {
                HtmlNode metaNode = htmlDoc.DocumentNode.SelectSingleNode("//meta[@name='description']");
                if (metaNode != null)
                {
                    rawDescription = metaNode.GetAttributeValue("content", string.Empty);
                    if (!string.IsNullOrWhiteSpace(rawDescription))
                    {
                        Debug.WriteLine($"[DescProvider][Parse] Fandom: Found meta description.");
                        Match match = Regex.Match(rawDescription, @"^\s*Not to be confused with .*?\.\s*(.*)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                        rawDescription = match.Success ? match.Groups[1].Value : rawDescription;
                    }
                }
                if (string.IsNullOrWhiteSpace(rawDescription)) // Fallback
                {
                    Debug.WriteLine($"[DescProvider][Parse] Fandom: Meta description failed, trying main content p.");
                    HtmlNode pNode = htmlDoc.DocumentNode.SelectSingleNode("//div[contains(@class,'mw-parser-output')]/p[normalize-space() and not(@class='caption')]");
                    if (pNode != null) { rawDescription = pNode.InnerText; }
                }
            }
            else // UESP
            {
                HtmlNode? pNode = htmlDoc.DocumentNode.SelectSingleNode("//div[@id='mw-content-text']//p[normalize-space()]");
                if (pNode != null && pNode.FirstChild?.Name == "i")
                {
                    HtmlNode nextPNode = pNode.SelectSingleNode("following-sibling::p[normalize-space()]");
                    if (nextPNode != null)
                    {
                        Debug.WriteLine("[DescProvider][Parse] UESP: First paragraph was italic/disambig, using next.");
                        rawDescription = nextPNode.InnerText;
                    }
                    else { Debug.WriteLine("[DescProvider][Parse] UESP: First paragraph was italic/disambig, but no next paragraph found."); }
                }
                else if (pNode != null)
                {
                    rawDescription = pNode.InnerText;
                }
            }
            // --- End Extraction Logic ---

            if (!string.IsNullOrWhiteSpace(rawDescription))
            {
                // General cleanup
                string cleaned = WebUtility.HtmlDecode(rawDescription).Trim();
                cleaned = Regex.Replace(cleaned, @"\[\d+\]|\[src\]|\[.*?\]", "").Trim();
                cleaned = Regex.Replace(cleaned, @"\s{2,}", " ");

                // Extract first sentence
                string finalSentenceOrCleanedParagraph;
                Match sentenceMatch = Regex.Match(cleaned, @"^([^.!?]+[.!?])");
                if (sentenceMatch.Success)
                {
                    finalSentenceOrCleanedParagraph = sentenceMatch.Groups[1].Value.Trim();
                }
                else
                {
                    Debug.WriteLine($"[DescProvider][Parse] Could not extract first sentence from '{cleaned.Substring(0, Math.Min(cleaned.Length, 50))}...'. Using cleaned paragraph.");
                    finalSentenceOrCleanedParagraph = cleaned.Length > 300 ? string.Concat(cleaned.AsSpan(0, 300), "...") : cleaned; // Use cleaned paragraph as fallback
                }

                // *** NEW: Word Count Validation ***
                string[] words = finalSentenceOrCleanedParagraph.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length < 5)
                {
                    Debug.WriteLine($"[DescProvider][Validation] Description rejected due to low word count ({words.Length}): '{finalSentenceOrCleanedParagraph}'");
                    return null; // Return null if word count is too low
                }
                // *** END NEW ***

                Debug.WriteLine($"[DescProvider][Parse] Successfully processed description for {pageUrl}. Word count: {words.Length}.");
                return finalSentenceOrCleanedParagraph; // Return the validated description
            }
            else
            {
                Debug.WriteLine($"[DescProvider][Parse] Could not extract description content from {pageUrl} (Site: {site}).");
            }
        }
        catch (HttpRequestException ex) { Debug.WriteLine($"[DescProvider][Parse] HTTP Error: {pageUrl} - {ex.StatusCode} {ex.Message}"); }
        catch (TaskCanceledException ex) { Debug.WriteLine($"[DescProvider][Parse] Timeout: {pageUrl} - {ex.Message}"); }
        catch (Exception ex) { Debug.WriteLine($"[DescProvider][Parse] Unexpected Error: {pageUrl} - {ex.Message}"); }
        return null;
    }

    // --- Helper classes for MediaWiki API JSON Deserialization ---
    private class MediaWikiQueryResult { [JsonPropertyName("query")] public MediaQuery? Query { get; set; } }
    private class MediaQuery { [JsonPropertyName("searchinfo")] public SearchInfo? SearchInfo { get; set; } [JsonPropertyName("search")] public List<SearchItem>? Search { get; set; } }
    private class SearchInfo { [JsonPropertyName("totalhits")] public int TotalHits { get; set; } }
    private class SearchItem { [JsonPropertyName("ns")] public int Ns { get; set; } [JsonPropertyName("title")] public string? Title { get; set; } [JsonPropertyName("pageid")] public int PageId { get; set; } [JsonPropertyName("snippet")] public string? Snippet { get; set; } }
}
