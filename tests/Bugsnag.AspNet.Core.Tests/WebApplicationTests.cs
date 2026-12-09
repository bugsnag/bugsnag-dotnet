using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bugsnag.Payload;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;
using Exception = System.Exception;

namespace Bugsnag.AspNet.Core.Tests
{
  [Route("mvc")]
  public class WebApplicationTestController : Controller
  {
    private readonly IClient _bugsnag;

    public WebApplicationTestController(IClient bugsnag)
    {
      _bugsnag = bugsnag;
    }

    [HttpGet("unhandled")]
    public IActionResult Unhandled()
    {
      throw new InvalidOperationException("controller failure");
    }

    [HttpGet("handled")]
    public IActionResult Handled()
    {
      _bugsnag.Notify(new Exception("controller handled"), Severity.Warning);
      return Ok("handled");
    }
  }

  /// <summary>
  /// Tests using the WebApplication (minimal hosting) model, which is the
  /// default hosting model for .NET 6+ templates and the only non-obsolete
  /// option from .NET 10 onwards.
  /// </summary>
  public class WebApplicationTests
  {
    private readonly FakeDelivery _delivery = new FakeDelivery();
    private readonly FakeSessionTracker _sessionTracker = new FakeSessionTracker();

    private class FakeDelivery : IDelivery
    {
       private readonly System.Collections.Concurrent.ConcurrentQueue<Report> _reports =
         new System.Collections.Concurrent.ConcurrentQueue<Report>();
       public Report[] Reports => _reports.ToArray();
       public void Send(IPayload payload)
       {
         if (payload is Report report)
         {
           _reports.Enqueue(report);
         }
       }
    }
    private class FakeSessionTracker : ISessionTracker
    {
       public int CreateSessionCalls { get; private set; }
       public Session CurrentSession { get; private set; }
       public void CreateSession()
       {
         CreateSessionCalls++;
         CurrentSession = new Session();
       }
     }


    private async Task<WebApplication> StartApp(
      string environment,
      Action<Configuration> configure,
      Action<WebApplication> pipeline,
      Action<IServiceCollection> services = null)
    {
      var builder = WebApplication.CreateBuilder(new[] { "--environment", environment });
      builder.WebHost.UseTestServer();
      builder.Services.AddBugsnag(configure);
      builder.Services.AddScoped<IClient>(sp => {
        var configuration = sp.GetRequiredService<IOptions<Configuration>>().Value;
        return new Client(configuration, _delivery, new Breadcrumbs(configuration), _sessionTracker);
      });
      services?.Invoke(builder.Services);

      var app = builder.Build();
      pipeline(app);
      await app.StartAsync();
      return app;
    }

    private static void ThrowingEndpoint(WebApplication app)
    {
      app.MapGet("/fail", context => throw new InvalidOperationException("endpoint failure"));
    }

    [Fact]
    public async Task SuccessfulRequestIsNotReported()
    {
      var app = await StartApp(Environments.Production, c => c.ApiKey = "123456", a => a.MapGet("/", context => context.Response.WriteAsync("OK")));
      try
      {
        var response = await app.GetTestClient().GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_delivery.Reports);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    [Fact]
    public async Task UnhandledEndpointExceptionIsReportedAndRethrown()
    {
      var app = await StartApp(Environments.Production, c => c.ApiKey = "123456", ThrowingEndpoint);
      try
      {
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.GetTestClient().GetAsync("/fail?id=1"));

        var report = Assert.Single(_delivery.Reports);
        Assert.False(report.Event.IsHandled);
        Assert.Equal("endpoint failure", report.OriginalException.Message);
        Assert.Equal("/fail", report.Event.Context);
        Assert.Equal("http://localhost/fail?id=1", report.Event.Request.Url);
        Assert.Equal("GET", report.Event.Request.HttpMethod);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    [Fact]
    public async Task DeveloperExceptionPageAddedByDefaultInDevelopmentIsReported()
    {
      // WebApplication automatically adds the developer exception page in the Development environment
      var app = await StartApp(Environments.Development, c => c.ApiKey = "123456", ThrowingEndpoint);
      try
      {
        var response = await app.GetTestClient().GetAsync("/fail");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var report = Assert.Single(_delivery.Reports);
        Assert.False(report.Event.IsHandled);
        Assert.Equal("/fail", report.Event.Context);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    [Fact]
    public async Task ExceptionHandlerPathExceptionIsReportedWithOriginalRequest()
    {
      var app = await StartApp(Environments.Production, c => c.ApiKey = "123456", a => {
        a.UseExceptionHandler("/error");
        a.MapGet("/error", context => context.Response.WriteAsync("error page"));
        ThrowingEndpoint(a);
      });
      try
      {
        var response = await app.GetTestClient().GetAsync("/fail");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("error page", await response.Content.ReadAsStringAsync());
        var report = Assert.Single(_delivery.Reports);
        Assert.False(report.Event.IsHandled);
        Assert.Equal("/fail", report.Event.Context);
        Assert.Equal("http://localhost/fail", report.Event.Request.Url);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    [Fact]
    public async Task ExceptionHandlerExceptionIsNotReportedWhenAutoNotifyDisabled()
    {
      var app = await StartApp(Environments.Production, c => { c.ApiKey = "123456"; c.AutoNotify = false; }, a => {
        a.UseExceptionHandler("/error");
        a.MapGet("/error", context => context.Response.WriteAsync("error page"));
        ThrowingEndpoint(a);
      });
      try
      {
        await app.GetTestClient().GetAsync("/fail");

        Assert.Empty(_delivery.Reports);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    [Fact]
    public async Task HandledNotifyFromEndpointIncludesRequest()
    {
      var app = await StartApp(Environments.Production, c => c.ApiKey = "123456", a => {
        a.MapPost("/manual", async context => {
          context.RequestServices.GetRequiredService<IClient>().Notify(new Exception("manual"), Severity.Info);
          await context.Response.WriteAsync("OK");
        });
      });
      try
      {
        var response = await app.GetTestClient().PostAsync("/manual", new StringContent("body"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = Assert.Single(_delivery.Reports);
        Assert.True(report.Event.IsHandled);
        Assert.Equal(Severity.Info, report.Event.Severity);
        Assert.Equal("POST", report.Event.Request.HttpMethod);
        Assert.Equal("http://localhost/manual", report.Event.Request.Url);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    [Fact]
    public async Task AutoCaptureSessionsCreatesSessionPerRequest()
    {
      var app = await StartApp(Environments.Production, c => { c.ApiKey = "123456"; c.AutoCaptureSessions = true; }, ThrowingEndpoint);
      try
      {
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.GetTestClient().GetAsync("/fail"));

        Assert.Equal(1, _sessionTracker.CreateSessionCalls);
        var events = (SessionEvents)_sessionTracker.CurrentSession["events"];
        Assert.Equal(1, events["unhandled"]);
        Assert.Same(_sessionTracker.CurrentSession, Assert.Single(_delivery.Reports).Event["session"]);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    [Fact]
    public async Task MvcControllerUnhandledExceptionIsReported()
    {
      var app = await StartApp(Environments.Production, c => c.ApiKey = "123456", a => {
        a.UseExceptionHandler("/error");
        a.MapGet("/error", context => context.Response.WriteAsync("error page"));
        a.MapControllers();
      }, s => s.AddControllers().AddApplicationPart(typeof(WebApplicationTestController).Assembly));
      try
      {
        var response = await app.GetTestClient().GetAsync("/mvc/unhandled");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var report = Assert.Single(_delivery.Reports);
        Assert.False(report.Event.IsHandled);
        Assert.Equal("controller failure", report.OriginalException.Message);
        Assert.Equal("/mvc/unhandled", report.Event.Context);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    [Fact]
    public async Task MvcControllerInjectedClientReportsHandledException()
    {
      var app = await StartApp(Environments.Production, c => c.ApiKey = "123456", a => a.MapControllers(),
        s => s.AddControllers().AddApplicationPart(typeof(WebApplicationTestController).Assembly));
      try
      {
        var response = await app.GetTestClient().GetAsync("/mvc/handled");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = Assert.Single(_delivery.Reports);
        Assert.True(report.Event.IsHandled);
        Assert.Equal(Severity.Warning, report.Event.Severity);
        Assert.Equal("http://localhost/mvc/handled", report.Event.Request.Url);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

#if NET8_0_OR_GREATER
    private class TestExceptionHandler : IExceptionHandler
    {
      private readonly bool _handles;

      public TestExceptionHandler(bool handles)
      {
        _handles = handles;
      }

      public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
      {
        if (!_handles)
        {
          return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsync("handled by IExceptionHandler", cancellationToken);
        return true;
      }
    }

    [Fact]
    public async Task IExceptionHandlerThatDoesNotHandleFallsBackAndIsReported()
    {
      var app = await StartApp(Environments.Production, c => c.ApiKey = "123456", a => {
        a.UseExceptionHandler("/error");
        a.MapGet("/error", context => context.Response.WriteAsync("error page"));
        ThrowingEndpoint(a);
      }, s => s.AddSingleton<IExceptionHandler>(new TestExceptionHandler(false)));
      try
      {
        var response = await app.GetTestClient().GetAsync("/fail");

        Assert.Equal("error page", await response.Content.ReadAsStringAsync());
        var report = Assert.Single(_delivery.Reports);
        Assert.False(report.Event.IsHandled);
        Assert.Equal("/fail", report.Event.Context);
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

    private Task<WebApplication> StartAppWithHandlingExceptionHandler(Action<WebApplication> useExceptionHandler, Action<IServiceCollection> services = null)
    {
      return StartApp(Environments.Production, c => c.ApiKey = "123456", a => {
        useExceptionHandler(a);
        a.MapGet("/error", context => context.Response.WriteAsync("error page"));
        ThrowingEndpoint(a);
      }, s => {
        s.AddSingleton<IExceptionHandler>(new TestExceptionHandler(true));
        services?.Invoke(s);
      });
    }

    private async Task AssertHandledByExceptionHandler(WebApplication app, int expectedReports)
    {
      try
      {
        var response = await app.GetTestClient().GetAsync("/fail");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("handled by IExceptionHandler", await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedReports, _delivery.Reports.Length);
        foreach (var report in _delivery.Reports)
        {
          Assert.False(report.Event.IsHandled);
          Assert.Equal("/fail", report.Event.Context);
        }
      }
      finally
      {
        await app.DisposeAsync();
      }
    }

#if NET10_0_OR_GREATER
    /// <summary>
    /// From .NET 10, ExceptionHandlerMiddleware does not emit the HandledException
    /// diagnostic event when an IExceptionHandler handles the exception, so Bugsnag
    /// does not report it by default.
    /// See https://learn.microsoft.com/dotnet/core/compatibility/aspnet-core/10/exception-handler-diagnostics-suppressed
    /// </summary>
    [Fact]
    public async Task IExceptionHandlerThatHandlesIsNotReportedByDefault()
    {
      var app = await StartAppWithHandlingExceptionHandler(a => a.UseExceptionHandler("/error"));

      await AssertHandledByExceptionHandler(app, 0);
    }

    [Fact]
    public async Task IExceptionHandlerThatHandlesIsReportedWhenDiagnosticsNotSuppressedViaOptions()
    {
      var app = await StartAppWithHandlingExceptionHandler(a => a.UseExceptionHandler(new ExceptionHandlerOptions {
        ExceptionHandlingPath = "/error",
        SuppressDiagnosticsCallback = context => false,
      }));

      await AssertHandledByExceptionHandler(app, 1);
    }

    [Fact]
    public async Task IExceptionHandlerThatHandlesIsReportedWhenDiagnosticsNotSuppressedViaServices()
    {
      var app = await StartAppWithHandlingExceptionHandler(a => a.UseExceptionHandler(),
        s => s.AddExceptionHandler(o => {
          o.ExceptionHandlingPath = "/error";
          o.SuppressDiagnosticsCallback = context => false;
        }));

      await AssertHandledByExceptionHandler(app, 1);
    }
#else
    [Fact]
    public async Task IExceptionHandlerThatHandlesIsReported()
    {
      var app = await StartAppWithHandlingExceptionHandler(a => a.UseExceptionHandler("/error"));

      await AssertHandledByExceptionHandler(app, 1);
    }
#endif
#endif
  }
}
