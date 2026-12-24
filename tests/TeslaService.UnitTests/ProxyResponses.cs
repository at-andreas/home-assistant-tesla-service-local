using System.Net;
using System.Text.Json;
using Xunit;

namespace TeslaService.UnitTests;

public class ProxyResponses {
    // All requests terminate at this handler, with no network or signer process.
    private sealed class LocalHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
            Calls++;
            return Task.FromResult(respond());
        }
    }

    private static async Task<JsonElement> Send(Func<HttpResponseMessage> respond) {
        var handler = new LocalHandler(respond);
        using var http = new HttpClient(handler);
        using var req = new HttpRequestMessage(HttpMethod.Post,"https://test.invalid/");
        try { return await CommandProxy.SendAsync(http,req); }
        finally { Assert.Equal(1,handler.Calls); }
    }

    private static Task<JsonElement> Reply(int status,string json) =>
        Send(()=>new HttpResponseMessage((HttpStatusCode)status) { Content=new StringContent(json) });

    [Theory]
    [InlineData(400,"invalid_field","parameters")]
    [InlineData(401,"","access")]
    [InlineData(403,"","access")]
    [InlineData(408,"","offline")]
    [InlineData(429,"","limit")]
    [InlineData(500,"unknown issuer","key")]
    [InlineData(500,"vehicle offline","offline")]
    [InlineData(500,"deadline exceeded","timeout")]
    [InlineData(500,"low_battery","battery")]
    [InlineData(500,"not supported","unsupported")]
    [InlineData(500,"handshake failed","session")]
    [InlineData(500,"insufficient scope","access")]
    [InlineData(500,"rate-limit","limit")]
    [InlineData(500,"unexpected","unknown")]
    public async Task MapsHttpErrorsWithoutForwardingPrivateData(int status,string reason,string expected) {
        var json = JsonSerializer.Serialize(new { error=reason, error_description="PRIVATE_SAMPLE_123" });
        Assert.Equal(expected,CommandProxy.FailureKey(status,json));
        var error = await Assert.ThrowsAsync<ServiceError>(()=>Reply(status,json));
        Assert.Equal(status<500 ? status : 502,error.Status);
        Assert.Contains(L10n.Get("proxy_cause_"+expected),error.Message);
        Assert.DoesNotContain("PRIVATE_SAMPLE_123",error.Message);
    }

    [Theory]
    [InlineData(200,409)]
    [InlineData(500,502)]
    public async Task VehicleRejectionDoesNotLeakFreeText(int status,int code) {
        const string body = """{"response":{"result":false,"reason":"PRIVATE SAMPLE 123"}}""";
        Assert.Equal("vehicle",CommandProxy.FailureKey(status,body));
        var error = await Assert.ThrowsAsync<ServiceError>(()=>Reply(status,body));
        Assert.Equal(code,error.Status);
        Assert.DoesNotContain("PRIVATE",error.Message);
        Assert.Contains(L10n.Get("proxy_cause_vehicle"),error.Message);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("not json")]
    public async Task MalformedSuccessReturnsBadGateway(string body) {
        var error = await Assert.ThrowsAsync<ServiceError>(()=>Reply(200,body));
        Assert.Equal(502,error.Status);
    }

    [Theory]
    [InlineData("""{"response":{"result":true}}""")]
    [InlineData("""{"response":{"updated_vehicles":1,"skipped_vehicles":{}}}""")]
    public async Task SuccessfulPayloadSurvivesResponseDisposal(string body) {
        var result = await Reply(200,body);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(body),result));
    }

    [Fact]
    public async Task TransportFailuresAreNotRetried() {
        var timeout = await Assert.ThrowsAsync<ServiceError>(()=>Send(()=>throw new TaskCanceledException()));
        var offline = await Assert.ThrowsAsync<ServiceError>(()=>Send(()=>throw new HttpRequestException()));
        Assert.Equal(504,timeout.Status);
        Assert.Equal(503,offline.Status);
        Assert.Equal("timeout",CommandProxy.FailureKey(500,"context deadline exceeded"));
    }
}
