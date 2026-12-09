# .NET 10 ASP.NET Core (MVC) Example Application

This example shows how you can use the BugSnag .NET notifier in a basic ASP.NET Core MVC app.

Try this out with [your own BugSnag account](https://app.bugsnag.com/user/new) by replacing the placeholder API key with your own. You'll be able to see how the errors are reported in the dashboard, how breadcrumbs are left, how errors are grouped and how they relate to the original source.

## Requirements

- Visual Studio 2026
- .NET 10.0 SDK

## Setup

The example project is set up to use Bugsnag packages built locally from source. Or, alternatively, you can use Visual Studio to install the latest version from `nuget.org`.

1. Clone the repo and run the build script from the repository root to build and generate the local packages:
    ```sh
    git clone https://github.com/bugsnag/bugsnag-dotnet.git
    cd bugsnag-dotnet
    .\build.ps1 --Target Pack
    ```

1. `cd` into this directory:
    ```sh
    cd examples/aspnetcore10-mvc
    ```

1. In the [Program.cs](Program.cs) file Replace the `API_KEY` placeholder with your own Bugsnag API key.

1. In the [aspnetcore10-mvc.csproj](aspnetcore10-mvc.csproj) file, make sure `Bugsnag.AspNet.Core` is included in your NuGet packages.

1. To report non-fatal exceptions, in the [HomeController.cs](Controllers/HomeController.cs) file, make sure to declare the `IClient` dependency where you want the Bugsnag client injected into your classes.

1. Build the application:
    ```sh
    dotnet build
    ```

1. Run the application:
    ```sh
    dotnet run
    ```

1. View the example page which will (most likely) be served at: http://localhost:5000

### Running with Docker

The Dockerfile uses Windows containers and must be built from the repository root, so that the locally packed notifier in `build/packages` is available. After running `.\build.ps1 --Target Pack`:

```sh
docker build -f examples/aspnetcore10-mvc/Dockerfile -t aspnetcore10-mvc .
docker run -p 8080:8080 aspnetcore10-mvc
```

## Exception handlers in .NET 10

From .NET 10, ASP.NET Core no longer emits diagnostics for exceptions that are handled by an `IExceptionHandler` (registered with `AddExceptionHandler<T>()`) whose `TryHandleAsync` returns `true`, so BugSnag does not report them by default. To continue reporting these exceptions, set `SuppressDiagnosticsCallback` to return `false`, as shown in [Program.cs](Program.cs):

```csharp
app.UseExceptionHandler(new ExceptionHandlerOptions
{
  ExceptionHandlingPath = "/Home/Error",
  SuppressDiagnosticsCallback = _ => false
});
```

See [Exception diagnostics are suppressed when IExceptionHandler.TryHandleAsync returns true](https://learn.microsoft.com/dotnet/core/compatibility/aspnet-core/10/exception-handler-diagnostics-suppressed) for more information.
