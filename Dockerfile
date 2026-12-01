# Use .NET 8 SDK for building
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy project file and restore
COPY ["FypKarls.csproj", "./"]
RUN dotnet restore "FypKarls.csproj"

# Copy source code and publish portable Linux DLL
COPY . .
RUN dotnet publish "FypKarls.csproj" -c Release -o /app/publish /p:UseAppHost=false

# Runtime image with OpenCV, SkiaSharp, Magick.NET, ONNX Runtime & FFmpeg support
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

# Install native Linux dependencies (Debian 12 Bookworm compatible)
RUN apt-get update && apt-get install -y --no-install-recommends \
    libgl1 \
    libglib2.0-0 \
    libgtk-3-0 \
    libfontconfig1 \
    libgomp1 \
    libgdiplus \
    ffmpeg \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Tune .NET GC for 512MB container memory limits (Render Free Tier)
ENV DOTNET_GCHeapHardLimit=0x16000000
ENV DOTNET_GCConserveMemory=9
ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 10000

# Dynamically bind to Render's $PORT (defaults to 10000 if unset)
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://+:${PORT:-10000} dotnet FypKarls.dll"]
