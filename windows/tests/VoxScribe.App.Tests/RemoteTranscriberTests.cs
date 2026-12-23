using System.Net;
using Shouldly;
using VoxScribe.Abstractions;
using VoxScribe.Speech;
using Xunit;

namespace VoxScribe.App.Tests;

/// <summary>One retry for a gateway hiccup, none for a refusal, and never a silent loss.</summary>
public sealed class RemoteTranscriberTests
{
    private sealed class Gateway(params HttpStatusCode?[] answers) : HttpMessageHandler
    {
        public string Body { get; init; } = """{"text":" hello "}""";

        public bool TimesOut { get; init; }

        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (TimesOut)
            {
                Calls++;
                throw new TaskCanceledException();
            }

            var answer = answers[Math.Min(Calls++, answers.Length - 1)] ?? throw new HttpRequestException("refused");
            return Task.FromResult(new HttpResponseMessage(answer) { Content = new StringContent(Body) });
        }
    }

    private static Task<(string? Text, int Calls, List<string> Reports)> RunAsync(params HttpStatusCode?[] answers) =>
        RunAsync(new Gateway(answers));

    private static async Task<(string? Text, int Calls, List<string> Reports)> RunAsync(Gateway gateway)
    {
        using var owned = gateway;
        var reports = new List<string>();
        await using var transcriber = new RemoteTranscriber(
            "http://localhost/v1", "m", null, reports.Add, gateway, TimeSpan.Zero);
        try
        {
            return (await transcriber.TranscribeAsync(new float[160], [], CancellationToken.None), gateway.Calls, reports);
        }
        catch (TranscriptionFailedException)
        {
            return (null, gateway.Calls, reports);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(null)]
    public async Task A_passing_failure_is_retried_once_and_not_reported(HttpStatusCode? first)
    {
        var (text, calls, reports) = await RunAsync(first, HttpStatusCode.OK);
        text.ShouldBe("hello");
        calls.ShouldBe(2);
        reports.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"text":1}""")]
    [InlineData("""{"error":"overloaded"}""")]
    [InlineData("<html>")]
    public async Task An_answer_without_text_is_a_failure_and_not_silence(string body)
    {
        var (text, _, reports) = await RunAsync(new Gateway(HttpStatusCode.OK) { Body = body });
        text.ShouldBeNull();
        reports.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_timeout_is_not_retried()
    {
        var (text, calls, _) = await RunAsync(new Gateway(HttpStatusCode.OK) { TimesOut = true });
        text.ShouldBeNull();
        calls.ShouldBe(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, 2)]
    [InlineData(null, 2)]
    [InlineData(HttpStatusCode.Unauthorized, 1)]
    public async Task A_lasting_failure_is_reported_once_and_thrown(HttpStatusCode? answer, int expectedCalls)
    {
        var (text, calls, reports) = await RunAsync(answer);
        text.ShouldBeNull();
        calls.ShouldBe(expectedCalls);
        reports.ShouldHaveSingleItem();
    }
}
