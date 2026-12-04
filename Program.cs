using System;
using System.IO;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// ASP.NET Core 8.0 unified host entry point for KXBIT Platform:
//   - Tab 1: LSB Steganography (KARLS Image/Video Steganography, Watermarking & Blind Auto-Extraction)
//   - Tab 2: MSB Reversible Scrambling (KXBIT 0-Pixel-Difference Image & Video Encryption, 7 Modules)
var builder = WebApplication.CreateBuilder(args);

// Allow up to 2 GB multipart uploads for high-resolution images and FFV1/MP4 videos
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 2147483648;
});

builder.Services.Configure<FormOptions>(options =>
{
    options.ValueLengthLimit = int.MaxValue;
    options.MultipartBodyLengthLimit = 2147483648;
    options.MultipartHeadersLengthLimit = int.MaxValue;
});

// Register API controllers, services, OpenAPI discovery, and CORS
builder.Services.AddControllers();
builder.Services.AddSingleton<FypKarls.Auth.AuthService>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

// Cross-Origin Isolation headers required for MSB FFmpeg WASM (SharedArrayBuffer)
app.Use(async (context, next) =>
{
    context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
    context.Response.Headers["Cross-Origin-Embedder-Policy"] = "credentialless";
    await next();
});

// Register additional MIME types for MSB Matroska FFV1 (.mkv), .kxv containers, WASM, and ES modules
var contentTypeProvider = new FileExtensionContentTypeProvider();
contentTypeProvider.Mappings[".mkv"] = "video/x-matroska";
contentTypeProvider.Mappings[".kxv"] = "application/octet-stream";
contentTypeProvider.Mappings[".wasm"] = "application/wasm";
contentTypeProvider.Mappings[".mjs"] = "application/javascript; charset=utf-8";

// Serve wwwroot static assets (Unified Shell + /lsb.html + /msb/index.html)
app.UseCors("AllowAll");
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = contentTypeProvider
});

app.UseRouting();
app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    platform = "KXBIT Unified Platform",
    modules = new[] { "LSB Steganography", "MSB Reversible Scrambling" }
}));
app.MapControllers();
app.MapFallbackToFile("index.html");

Console.WriteLine("===============================================================");
Console.WriteLine("KXBIT Unified Platform Started (LSB Steganography + MSB Scrambling)");
Console.WriteLine("Open your browser at: http://localhost:5000");
Console.WriteLine("===============================================================");

app.Run();
