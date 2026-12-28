using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Fastasys.ApiService.Conventions;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Payments.Hosted;

public sealed class ForeningLetPaymentOptions
{
    public const string Section = "OnlinePaymentPilot:ForeningLet";
    public string? ApiUsername { get; set; }
    public string? ApiPassword { get; set; }
    public int ActivityId { get; set; }
    public string AccountReference { get; set; } = "";
}

public sealed class ForeningLetPaymentProvider(
    HttpClient client,
    IOptions<ForeningLetPaymentOptions> settings,
    TimeProvider clock, ILogger<ForeningLetPaymentProvider>? logger = null
) : IHostedPaymentProvider
{
    public const string ProviderKey = "ForeningLet";
    private static readonly Uri ApiBaseAddress = new("https://foreninglet.dk/api/");
    private const string CheckoutPath = "/main/apiredirectcreditcardwindow/";
    private readonly ForeningLetPaymentOptions _options = settings.Value;

    public string Key => ProviderKey;
    public string AccountReference => _options.AccountReference;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.ApiUsername)
        && !_options.ApiUsername.Contains(':')
        && !string.IsNullOrWhiteSpace(_options.ApiPassword)
        && _options.ActivityId > 0
        && !string.IsNullOrWhiteSpace(AccountReference)
        && AccountReference.Length <= 128;

    public async Task<string> CreateMemberAsync(int participantId, string reference, PaymentContact? contact, CancellationToken ct)
    {
        // Keep the synthetic default for the isolated pilot; opt-in sends only the four permitted contact fields.
        object details = contact is null
            ? new { first_name = $"Fastasys {participantId} {reference}", activity_ids = new[] { _options.ActivityId } }
            : new { first_name = contact.FirstName, last_name = contact.LastName, email = contact.Email, mobile = contact.Mobile, activity_ids = new[] { _options.ActivityId } };
        if (contact is not null && contact.Validated() != contact) throw new HostedPaymentProviderException();
        var envelope = await RequestAsync<MemberEnvelope>(
            HttpMethod.Post, "member?version=1", HttpStatusCode.Created, new { member = details }, ct, "member-create");
        return Id(envelope.Member?.Id);
    }

    public async Task UpdateMemberContactAsync(string memberId, PaymentContact contact, CancellationToken ct)
    {
        if (contact.Validated() != contact) throw new HostedPaymentProviderException();
        var id = NumericId(memberId);
        // Deliberately omit activity_ids: the provider treats that field as replacement of the full activity list.
        var details = new Dictionary<string, string> { ["first_name"] = contact.FirstName };
        if (contact.LastName.Length > 0) details["last_name"] = contact.LastName;
        if (contact.Email.Length > 0) details["email"] = contact.Email;
        if (contact.Mobile.Length > 0) details["mobile"] = contact.Mobile;
        var envelope = await RequestAsync<MemberEnvelope>(HttpMethod.Put,
            $"member/id/{id.ToString(CultureInfo.InvariantCulture)}?version=1", HttpStatusCode.OK,
            new { member = details }, ct, "member-update");
        if (Id(envelope.Member?.Id) != memberId) throw new HostedPaymentProviderException();
    }

    public async Task<HostedCheckout> CreateInvoiceAsync(string memberId, decimal amount, string reference, CancellationToken ct)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount) throw new HostedPaymentProviderException();
        var envelope = await RequestAsync<InvoiceEnvelope>(
            HttpMethod.Post,
            "invoice?version=1",
            HttpStatusCode.Created,
            new { invoice = new { member_id = NumericId(memberId), description = InvoiceDescription(reference), amount } },
            ct, "invoice-create"
        );
        var checkout = Checkout(envelope.Invoice, reference);
        if (checkout.Amount != amount) throw new HostedPaymentProviderException();
        return checkout;
    }

    public async Task<HostedCheckout> GetInvoiceAsync(string invoiceId, string reference, CancellationToken ct)
    {
        var id = NumericId(invoiceId);
        var invoice = await RequestAsync<Invoice>(
            HttpMethod.Get,
            $"invoice/id/{id.ToString(CultureInfo.InvariantCulture)}?version=1",
            HttpStatusCode.OK,
            null,
            ct, "invoice-read"
        );
        var checkout = Checkout(invoice, reference);
        if (checkout.InvoiceId != invoiceId) throw new HostedPaymentProviderException();
        return checkout;
    }

    public async Task<PaymentEvidence> ReadEvidenceAsync(
        string memberId, string invoiceId, decimal amount, DateTime createdAt, CancellationToken ct
    )
    {
        var member = NumericId(memberId);
        _ = NumericId(invoiceId);
        var from = ConventionTime.DateFromStoredUtc(createdAt);
        var to = ConventionTime.DateAt(clock.GetUtcNow());

        // The documented payment history covers at most 31 dates, based on the booking date.
        // Do not infer settlement outside that window or from a non-existent/expired invoice.
        if (to < from || to.DayNumber - from.DayNumber > 30) return PaymentEvidence.ManualReviewRequired;

        var rows = await RequestAsync<PaymentHistoryRow?[]>(
            HttpMethod.Get,
            $"payments/startdate/{from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}/enddate/{to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}?version=1",
            HttpStatusCode.OK,
            null,
            ct, "payment-evidence"
        );

        if (rows.Any(row => row is null || (row.MemberId == member && string.IsNullOrEmpty(row.InvoiceId))))
            return PaymentEvidence.ManualReviewRequired;
        var matching = rows.OfType<PaymentHistoryRow>().Where(row => row.InvoiceId == invoiceId).ToArray();
        if (matching.Length == 0) return PaymentEvidence.AwaitingPayment;

        // A single, exact payment for this debtor and invoice is useful evidence. The API does
        // not expose a currency or unique transaction identifier here. Partial payments, refunds,
        // duplicate/unclear entries and any other ambiguity require review, never automatic posting.
        return matching is [var row]
            && row.MemberId == member
            && row.Date is { } date && date >= from && date <= to
            && row.Type == "Payment"
            && row.Debit == 0m
            && row.Credit == amount
            ? PaymentEvidence.ExactPaymentObserved
            : PaymentEvidence.ManualReviewRequired;
    }

    private async Task<T> RequestAsync<T>(
        HttpMethod method, string path, HttpStatusCode expectedStatus, object? body, CancellationToken ct, string operation
    ) where T : class
    {
        if (!IsConfigured) throw new HostedPaymentProviderException();
        var started = Stopwatch.GetTimestamp();
        try
        {
            // Fixed HTTPS origin; the registered HTTP handler does not follow redirects.
            using var request = new HttpRequestMessage(method, new Uri(ApiBaseAddress, path));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.ApiUsername}:{_options.ApiPassword}"))
            );
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await client.SendAsync(request, ct);
            if (response.StatusCode != expectedStatus) throw new HostedPaymentProviderException();
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct) ?? throw new HostedPaymentProviderException();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new HostedPaymentProviderException();
        }
        finally
        {
            logger?.LogInformation("ForeningLet {Operation} took {ElapsedMs} ms", operation, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private static string InvoiceDescription(string reference) => $"Fastaval tilmelding {reference}";

    public bool IsAllowedCheckoutUrl(string url) => ValidCheckoutUrl(url);

    private static bool ValidCheckoutUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.IdnHost.Equals(ApiBaseAddress.Host, StringComparison.OrdinalIgnoreCase)
        && uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 && uri.Query.Length == 0
        && uri.AbsolutePath.StartsWith(CheckoutPath, StringComparison.Ordinal)
        && uri.AbsolutePath.Length > CheckoutPath.Length;

    private static HostedCheckout Checkout(Invoice? invoice, string reference)
    {
        if (invoice?.TotalAmount is not > 0 || invoice.Text != InvoiceDescription(reference)
            || (invoice.CheckoutUrl is { Length: > 0 } url && !ValidCheckoutUrl(url)))
            throw new HostedPaymentProviderException();

        // A verified invoice ID can be retained even if the checkout URL is not provided yet.
        return new HostedCheckout(Id(invoice.Id), invoice.TotalAmount.Value,
            string.IsNullOrEmpty(invoice.CheckoutUrl) ? null : new Uri(invoice.CheckoutUrl).AbsoluteUri);
    }

    private static long NumericId(string id) =>
        long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0
            ? number : throw new HostedPaymentProviderException();

    private static string Id(long? number) => number is > 0
        ? number.Value.ToString(CultureInfo.InvariantCulture) : throw new HostedPaymentProviderException();

    private sealed record MemberEnvelope(Member? Member);
    private sealed record Member(long? Id);
    private sealed record InvoiceEnvelope(Invoice? Invoice);
    private sealed record Invoice(
        long? Id,
        string? Text,
        [property: JsonPropertyName("total_amount")] decimal? TotalAmount,
        [property: JsonPropertyName("credit_card_payment_url")] string? CheckoutUrl
    );
    private sealed record PaymentHistoryRow(long? MemberId, string? InvoiceId, DateOnly? Date, decimal? Debit, decimal? Credit, string? Type);
}
