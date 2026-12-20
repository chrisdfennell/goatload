using System.Net;
using System.Text;

namespace Goatload.Core.Tests.Fakes;

/// <summary>A web of fixed pages for HttpClient: url -> (content type, body); anything else is a 404.</summary>
public sealed class FakeWeb : HttpMessageHandler
{
    public Dictionary<string, (string Type, string Body)> Pages { get; } = [];
    public List<HttpRequestMessage> Requests { get; } = [];

    public FakeWeb Serve(string url, string type, string body) { Pages[url] = (type, body); return this; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request);
        if (!Pages.TryGetValue(request.RequestUri!.AbsoluteUri, out var p))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(p.Body, Encoding.UTF8, p.Type),
            RequestMessage = request,
        });
    }
}
