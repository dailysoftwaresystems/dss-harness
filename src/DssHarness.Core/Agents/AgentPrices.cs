using DssHarness.Core.Configuration;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents;

/// <summary>
/// A cost counted from a request's usage at its model's prices, with no number of the tool's own: a model with no
/// price is unknown, never zero, and the answer says the keys to fill.
/// </summary>
public static class AgentPrices
{
    /// <summary>
    /// The cost of <paramref name="usage"/> on <paramref name="model"/>, in its provider's currency: each kind of
    /// token at that kind's price per million, each search at the provider's price for a thousand, and a prompt over
    /// the model's <c>largePrompt.overTokens</c> at its large-prompt prices.
    /// </summary>
    /// <param name="provider">The model's provider, whose search price and currency hold.</param>
    /// <param name="model">The model that served the request, whose prices hold.</param>
    /// <param name="usage">One request's usage, as its provider reported it: its prompt is counted from it.</param>
    /// <returns>
    /// The cost, or <see langword="null"/> where a kind the request used holds no price - the cost is unknown, never
    /// zero - and <see cref="UnknownOf"/> says the keys that would fill it. A finite number always: a price the
    /// configuration accepts is within the largest number a cost is counted in (<see cref="Countable"/>), and a request's
    /// tokens and searches are whole numbers, so no request's cost passes the largest double; one past a decimal's range is
    /// refused where it is kept (<see cref="InDecimal"/>).
    /// </returns>
    public static double? CostOf(AgentProviderConfig provider, AgentModelConfig model, AgentUsage usage)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(usage);

        var cost = 0.0;

        foreach (var (_, count, price) in Charges(provider, model, usage))
        {
            if (price is not { } at)
            {
                return null;
            }

            cost += count * at;
        }

        return cost;
    }

    /// <summary>The prices a request on <paramref name="model"/> was counted at, as a refusal names them: the provider, the model and the key of each kind it used.</summary>
    /// <param name="provider">The model's provider.</param>
    /// <param name="model">The model that served the request.</param>
    /// <param name="usage">The request's usage, whose kinds name the keys.</param>
    internal static string PricedAt(AgentProviderConfig provider, AgentModelConfig model, AgentUsage usage)
        => PricedAt(provider.Name, model.Code, KeysOf(provider, model, usage));

    /// <summary>
    /// The keys of <paramref name="model"/>'s entry that priced each kind <paramref name="usage"/> used, as the one choice of
    /// a price makes it (<see cref="Charges"/>): the large-prompt set's (<c>largePrompt.priceOutput</c>) where the prompt was
    /// over its bound, the flat set's otherwise - what a refusal of a sum the request's cost passed names.
    /// </summary>
    /// <param name="provider">The model's provider.</param>
    /// <param name="model">The model that served the request.</param>
    /// <param name="usage">The request's usage.</param>
    internal static IReadOnlyList<string> KeysOf(AgentProviderConfig provider, AgentModelConfig model, AgentUsage usage)
        => [.. Charges(provider, model, usage).Select(charge => charge.Key)];

    /// <summary>
    /// <paramref name="amount"/> - a sum of what was spent: an attempt's, a part of it, an advice's, a step's totals, the
    /// run's spend - where it is a finite number, which every sum of costs is counted in; else the charge that made it
    /// refused (<see cref="HarnessExit.ConfigInvalid"/>), naming the prices it was counted at. The one rule of a sum's double
    /// range, read wherever costs are summed, so none reaches a record, the run's state or its budget as a number no file
    /// holds, and none ends a session as a defect.
    /// </summary>
    /// <param name="amount">The sum, as it was counted.</param>
    /// <param name="what">What it is, as the refusal names it: "what attempt 2 spent".</param>
    /// <param name="pricedAt">The prices it was counted at, as <see cref="PricedAt(string?, string?, IReadOnlyList{string})"/> says them; asked only where it is refused.</param>
    /// <returns>The amount.</returns>
    /// <exception cref="HarnessException">Where it is no finite number.</exception>
    internal static double Counted(double amount, string what, Func<string> pricedAt)
        => double.IsFinite(amount) ? amount : throw PastCounting(what, LargestDouble, pricedAt);

    /// <summary>
    /// <paramref name="cost"/> as a run's usage keeps a cost it counted (<see cref="AgentCost"/>): a decimal, the number a
    /// released run's records and answers hold a cost in, so a cost past a decimal's range - about 7.9e28, the largest
    /// number a cost is counted in (<see cref="Countable"/>) - is refused as a sum past the largest double is
    /// (<see cref="Counted"/>), naming the range it passes, and never ends the run as a defect.
    /// </summary>
    /// <param name="cost">The cost, as it was counted.</param>
    /// <param name="what">What it is, as the refusal names it.</param>
    /// <param name="pricedAt">The prices it was counted at; asked only where it is refused.</param>
    /// <exception cref="HarnessException">Where it is past a decimal's range.</exception>
    internal static decimal InDecimal(double cost, string what, Func<string> pricedAt)
        => Countable(cost) ? Decimal(cost) : throw PastCounting(what, LargestCountable, pricedAt);

    /// <summary>
    /// <paramref name="amount"/> as a decimal of the fifteen digits a double holds for certain: five thousandths of a dollar are
    /// <c>0.005</c>, as every release's records and answers say a cost. The one owner of it, and never the language's own
    /// conversion: since .NET 11 that one writes out the double's binary value, <c>0.0050000000000000001040834086</c>.
    /// </summary>
    /// <param name="amount">The amount, finite.</param>
    /// <exception cref="OverflowException">Where it is past a decimal's range.</exception>
    internal static decimal Decimal(double amount)
        => decimal.Parse(amount.ToString("G15", System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether <paramref name="amount"/> is a number a cost is counted in: finite, and within a decimal's range - the number
    /// a run's usage keeps a cost in (<see cref="AgentCost"/>), about 7.9e28 at most. The one rule of that range: a cost past
    /// it is refused as it is charged (<see cref="InDecimal"/>), and an amount in dollars given past it - a price, a run's
    /// budget, the share of it an agent is held to - is refused where it is given (<see cref="PastCountingProblem"/>), so no
    /// request is sent at a price, nor an agent held to a bound, no cost can be counted at.
    /// </summary>
    /// <param name="amount">The amount.</param>
    internal static bool Countable(double amount)
    {
        if (!double.IsFinite(amount))
        {
            return false;
        }

        try
        {
            _ = Decimal(amount);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// What is wrong with <paramref name="amount"/>, an amount in dollars given - a price, a run's budget, the share of it an
    /// agent is held to - where it is no number a cost is counted in (<see cref="Countable"/>): words naming it and saying
    /// what was found - that it is no finite number, or, above zero, that it is past the largest number a cost is counted
    /// in; null where it is one, and where it is at or below zero, which each giver refuses or reads in its own words (a
    /// price or a budget below zero refused as one, a share overspent held to nothing).
    /// </summary>
    /// <param name="what">What it is, as the words name it: "budget.usd".</param>
    /// <param name="amount">The amount.</param>
    internal static string? PastCountingProblem(string what, double amount)
        => !double.IsFinite(amount) ? $"{what} is no finite number, found {amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            : amount > 0 && !Countable(amount) ? $"{what} is past the largest number a cost is counted in (about 7.9e28), found {amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            : null;

    /// <summary>
    /// Two costs a run's usage keeps (<see cref="AgentCost"/>) added: their sum, or - past a decimal's range, the largest
    /// number a cost is counted in - the charge refused as one past it is (<see cref="InDecimal"/>), never a defect.
    /// </summary>
    /// <param name="one">One cost.</param>
    /// <param name="other">The other.</param>
    /// <param name="what">What the sum is, as the refusal names it.</param>
    /// <param name="pricedAt">The prices they were counted at; asked only where it is refused.</param>
    /// <exception cref="HarnessException">Where the sum is past a decimal's range.</exception>
    internal static decimal Plus(decimal one, decimal other, string what, Func<string> pricedAt)
    {
        try
        {
            return one + other;
        }
        catch (OverflowException)
        {
            throw PastCounting(what, LargestCountable, pricedAt);
        }
    }

    /// <summary>The words of a decimal's range, the largest number a cost is counted in (<see cref="Countable"/>), as a refusal of a cost past it says them.</summary>
    private const string LargestCountable = "the largest number a cost is counted in";

    /// <summary>The words of a double's range, which a sum of costs is counted in (<see cref="Counted"/>), as a refusal of a sum past it says them.</summary>
    private const string LargestDouble = "the largest double";

    /// <summary>
    /// The refusal of a cost, or a sum of costs, past the range it is counted in: what it is, the range it passes
    /// (<see cref="LargestCountable"/> or <see cref="LargestDouble"/>), and the prices it was counted at.
    /// </summary>
    private static HarnessException PastCounting(string what, string past, Func<string> pricedAt)
        => new(
            HarnessExit.ConfigInvalid,
            $"{what} is past {past}, at the prices of {pricedAt()}; nothing of it was charged: give the model prices a cost can be counted at");

    /// <summary>
    /// The prices a cost was counted at, as a refusal names them: the provider and the model, where known, and each key of
    /// the model's entry that priced it.
    /// </summary>
    /// <param name="provider">The provider; null where not known.</param>
    /// <param name="model">The model; null where not known.</param>
    /// <param name="keys">The keys that priced it; none where not known.</param>
    internal static string PricedAt(string? provider, string? model, IReadOnlyList<string> keys)
    {
        var named = provider is null ? $"model '{model ?? "not named"}'" : $"providers '{provider}', model '{model ?? "not named"}'";
        return keys.Count == 0 ? named : $"{named}: {string.Join(", ", keys)}";
    }

    /// <summary>Why a request's cost is unknown: the sentence the report says, naming the model and every key its entry holds none of that the request used.</summary>
    /// <param name="provider">The model's provider.</param>
    /// <param name="model">The model that served the request.</param>
    /// <param name="usage">One request's usage, whose kinds name the keys that would fill.</param>
    /// <returns>The sentence, as a report says it.</returns>
    public static string UnknownOf(AgentProviderConfig provider, AgentModelConfig model, AgentUsage usage)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(usage);

        return NoPrice(provider, model, [.. Charges(provider, model, usage).Where(charge => charge.Price is null).Select(charge => charge.Key)]);
    }

    /// <summary>
    /// Why a step held to a budget may not start on <paramref name="model"/>: the cost a budget is charged with is counted
    /// from the model's prices, so a run under one needs the price of every kind its requests are billed by before its
    /// first request - input, cache read and output on every provider, and the cache write a provider's
    /// requests make, flat and, where the model has one, in its large-prompt set - and its provider's prices in the
    /// budget's currency; null where it has them.
    /// </summary>
    /// <param name="provider">The model's provider, whose currency holds.</param>
    /// <param name="model">The model the step starts on.</param>
    /// <param name="uses">A token of each kind every request of the run's provider is billed by: <see cref="EveryRequestUses"/>, and what its requests add.</param>
    /// <returns>The sentence the refusal says, naming the keys to fill; null where nothing is missing.</returns>
    public static string? BudgetRefusal(AgentProviderConfig provider, AgentModelConfig model, AgentUsage uses)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(uses);

        // A request whose prompt is over the model's large-prompt bound is priced by that set alone: its prices of the same
        // kinds are needed too, or a request past the bound could not be counted once the step is under way.
        AgentUsage[] probes = model.LargePrompt is { } large ? [uses, uses with { InputTokens = large.OverTokens + 1 }] : [uses];
        string[] missing = [.. probes.SelectMany(probe => Charges(provider, model, probe)).Where(charge => charge.Price is null).Select(charge => charge.Key)];

        return missing.Length > 0 ? $"{NoPrice(provider, model, missing)}, and a budget is charged with the cost counted from them"
            : provider.Currency is { } currency && !string.Equals(currency, BudgetCurrency, StringComparison.Ordinal)
                ? $"providers '{provider.Name}' prices its models in {currency}, and a budget is counted in {BudgetCurrency}"
                : null;
    }

    /// <summary>The currency a budget is counted in: what <c>maxBudgetUsd</c> says.</summary>
    public const string BudgetCurrency = "USD";

    /// <summary>
    /// A token of each kind every request of every provider may be billed by - input missed and hit, and output - whose
    /// prices a budget needs first: what a provider whose requests write no cache of their own is billed by.
    /// </summary>
    public static readonly AgentUsage EveryRequestUses = new(InputTokens: 1, OutputTokens: 1, CacheReadTokens: 1, CacheWriteTokens: 0, CacheWrite1hTokens: 0, Searches: 0);

    /// <summary>The sentence of a price missing: the model, and each key of its entry that would fill it.</summary>
    private static string NoPrice(AgentProviderConfig provider, AgentModelConfig model, IReadOnlyList<string> keys)
        => $"no price for '{model.Code}' (providers '{provider.Name}', model '{model.Code}': {string.Join(", ", keys)})";

    /// <summary>
    /// The prices that price a request of <paramref name="usage"/> on <paramref name="model"/>: of the model's, the large-prompt set
    /// alone where its prompt - input, cache writes and cache reads together, as a provider that prices by length counts it -
    /// is over the model's <c>largePrompt.overTokens</c>, a kind that set lacks unknown, never the flat price; the flat
    /// prices otherwise; and <paramref name="provider"/>'s price of a search where the request made one, none where it made
    /// none. The one choice of them, read by the charges a cost and its keys are made of (<see cref="Charges"/>)
    /// and by the price a turn keeps a copy of (<see cref="Orchestration.Flow.FlowStepPrice.Of"/>).
    /// </summary>
    /// <param name="provider">The model's provider.</param>
    /// <param name="model">The model that served the request.</param>
    /// <param name="usage">The request's usage, whose prompt is counted from it.</param>
    internal static (bool Large, double? InputMiss, double? InputHit, double? Output, double? CacheWrite, double? CacheWrite1h, double? PerThousandSearches) SetOf(AgentProviderConfig provider, AgentModelConfig model, AgentUsage usage)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(usage);

        var prompt = usage.InputTokens + usage.CacheWriteTokens + usage.CacheWrite1hTokens + usage.CacheReadTokens;
        var searches = usage.Searches > 0 ? provider.PricePerThousandSearches : null;

        return model.LargePrompt is { } set && prompt > set.OverTokens
            ? (true, set.PriceInputMiss, set.PriceInputHit, set.PriceOutput, set.PriceCacheWrite, set.PriceCacheWrite1h, searches)
            : (false, model.PriceInputMiss, model.PriceInputHit, model.PriceOutput, model.PriceCacheWrite, model.PriceCacheWrite1h, searches);
    }

    /// <summary>
    /// The one choice of a price for each kind the request used, read by the cost and by its unknown alike: the key that
    /// prices it, how many it was billed by (tokens per million, searches per thousand), and the price, null where the
    /// configuration holds none. A request whose prompt - input, cache writes and cache reads together, as a provider
    /// that prices by length counts it - is over the model's <c>largePrompt.overTokens</c> is priced by the large-prompt
    /// set alone: a kind that set lacks is unknown, never the flat price, which would count the request short.
    /// </summary>
    private static IEnumerable<(string Key, double Count, double? Price)> Charges(AgentProviderConfig provider, AgentModelConfig model, AgentUsage usage)
    {
        var set = SetOf(provider, model, usage);
        var prefix = set.Large ? "largePrompt." : string.Empty;

        (string Kind, long Tokens, double? Price)[] kinds =
        [
            ("priceInputMiss", usage.InputTokens, set.InputMiss),
            ("priceInputHit", usage.CacheReadTokens, set.InputHit),
            ("priceOutput", usage.OutputTokens, set.Output),
            ("priceCacheWrite", usage.CacheWriteTokens, set.CacheWrite),
            ("priceCacheWrite1h", usage.CacheWrite1hTokens, set.CacheWrite1h),
        ];

        foreach (var (kind, tokens, price) in kinds.Where(kind => kind.Tokens > 0))
        {
            yield return (prefix + kind, tokens / 1_000_000.0, price);
        }

        if (usage.Searches > 0)
        {
            yield return ("pricePerThousandSearches", usage.Searches / 1000.0, set.PerThousandSearches);
        }
    }
}
