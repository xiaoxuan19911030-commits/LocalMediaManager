using System.Net;

namespace LocalMediaManager.Bridge;

internal static class ScopedProviderHttp
{
    internal static async Task<HttpResponseMessage> GetAsync(HttpClient client, Uri uri, Uri credentialOrigin,
        string? cookie, CancellationToken token)
    {
        Uri current = uri;
        for (int redirect = 0; redirect <= 5; redirect++) {
            if (current.Scheme is not ("http" or "https"))
                throw new InvalidDataException("来源跳转到了不支持的协议。");
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (!string.IsNullOrWhiteSpace(cookie) && CredentialHostMatches(current, credentialOrigin))
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (!IsRedirect(response.StatusCode) || response.Headers.Location is null) return response;
            Uri next = response.Headers.Location.IsAbsoluteUri
                ? response.Headers.Location : new Uri(current, response.Headers.Location);
            response.Dispose();
            current = next;
        }
        throw new HttpRequestException("来源重定向次数超过安全上限。");
    }

    internal static bool CredentialHostMatches(Uri target, Uri origin)
    {
        if (origin.Scheme == Uri.UriSchemeHttps && target.Scheme != Uri.UriSchemeHttps) return false;
        if (target.Host.Equals(origin.Host, StringComparison.OrdinalIgnoreCase)) return true;
        static string WithoutWww(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        return WithoutWww(target.Host).Equals(WithoutWww(origin.Host), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
