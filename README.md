<br />
<div align="center">
  <a href="https://github.com/vagueposter/DLsiteMetadata">
    <img src="documentation/icon.png" alt="Logo" width="256" height="256">
  </a>

<h3 align="center">DLsiteMetadata</h3>

  <p align="center">
    Playnite metadata plugin that fetch from DLsite 
  </p>

[![CodeFactor](https://www.codefactor.io/repository/github/vagueposter/dlsitemetadata/badge)](https://www.codefactor.io/repository/github/vagueposter/dlsitemetadata)
[![GitHub release (latest by date)](https://img.shields.io/github/v/release/vagueposter/DLsiteMetadata)](https://github.com/vagueposter/DLsiteMetadata/releases/latest)
![Language](https://img.shields.io/github/languages/top/vagueposter/DLsiteMetadata)
[![GitHub](https://img.shields.io/github/license/vagueposter/DLsiteMetadata)](https://github.com/vagueposter/DLsiteMetadata/blob/master/LICENSE)  
![GitHub downloads](https://img.shields.io/github/downloads/vagueposter/DLsiteMetadata/total)
![GitHub stars](https://img.shields.io/github/stars/vagueposter/DLsiteMetadata?style=social)
</div>

### Installation

1. Download and install the latest release from the [releases page](https://github.com/vagueposter/DLsiteMetadata/releases/latest).

## Usage

Supported [fields](https://api.playnite.link/docs/api/Playnite.SDK.Plugins.MetadataField.html):
- Age Rating
- Background Image
- Community Score
- Cover Image
- Description
- Developers
- Features
- Genres
- Icon
- Links
- Name
- Publishers
- Release Date
- Series
- Tags

### Getting metadata directly from the game page

If you can't find the game you're looking for in the search results, you can get the metadata directly from the game page, there are two ways to do so.   


1. Set the game name as either the full URL or the work ID (RJ150726) of the game you want to fetch metadata from.
2. Set a new link to the game with the name `dlsite` and the link's URL or directly the work ID (RJ150726).

#### Example

<img src="documentation/addLinkGuide.jpg" alt="Logo">

In both cases, the plugin will fetch the metadata from the game page and set it to the game.

### DLsite Region Lock Bypass

For products unavailable in your country/region, you can bypass DLsite geoblocking automatically or with a manual proxy.

#### Automatic VPNGate Proxy

Enable **Enable Automatic VPNGate Proxy** in the plugin settings to automatically fetch metadata for region-locked titles through a Japanese server.

- **How it works:** Uses the bundled `proxygate` userspace bridge to connect to a Japanese node from [VPNGate](https://www.vpngate.net/en/) over a local SOCKS5 tunnel without admin rights or system-wide network changes.
- **On-demand bypass:** Direct connections are used first, and only region-locked products are retried through the Japanese tunnel.

#### Manual Proxy Configuration

As an alternative to the above you can **Enable Manual Proxy** to route all DLsite metadata and search requests through your configured proxy server.

- **Supported Protocols:** HTTP, HTTPS, SOCKS4 (including SOCKS4a), and SOCKS5.
- **Authentication:** Supports optional Username and Password authentication.

### Community Score Scaling

The plugin provides customizable **Score Scaling** to map a realistic DLsite rating range to Playnite's `0–100` Community Score:

- **Default Minimum Rating (Score 0):** `3.8` (Ratings at or below 3.8 are assigned a score of `0`)
- **Default Maximum Rating (Score 100):** `5.0` (Ratings at or above 5.0 are assigned a score of `100`)

#### Scaling Examples (Default 3.8 – 5.0 Range):
| DLsite Rating | Playnite Community Score |
|---------------|--------------------------|
| 3.80 or below | 0                        |
| 4.10          | 25                       |
| 4.40          | 50                       |
| 4.70          | 75                       |
| 5.00          | 100                      |

> **Tip:** If you prefer unscaled linear conversion (0.0 – 5.0 mapped directly to 0 – 100), set **Minimum Rating** to `0.0` and **Maximum Rating** to `5.0` in the plugin settings.

### Configuration

You can configure the plugin by going to the plugin settings and setting the following values:

| Name                                   | Default value  | Description                                                                  |
|----------------------------------------|----------------|------------------------------------------------------------------------------|
| Game category                          | All categories | What DLsite category should the plugin fetch from                            |
| Page Language                          | English        | The page locale language                                                     |
| Assign DLsite genres to                | Genres         | Which Playnite field should the plugin assign DLsite Genres to               |
| Assign Supported languages to          | None           | Which Playnite field should the plugin assign DLsite Supported languages to  |
| Include AI-generated works in search   | No             | This will include AI-generated works in the search results                   |
| Include Illustrators as Developers     | No             | This will include Illustrators in the Developers field in Playnite           |
| Include Scenario Writers as Developers | No             | This will include Scenario Writers in the Developers field in Playnite       |
| Include Music Creators as Developers   | No             | This will include Music Creators in the Developers field in Playnite         |
| Include Voice Actors as Developers     | No             | This will include Voice Actors in the Developers field in Playnite           |
| Include Product Format as Features     | Yes            | This will include the Product Format in the Features field in Playnite       |
| Include File Format as Features        | No             | This will include the File Format in the Features field in Playnite          |
| Max Search Results                     | 30             | Maximum amount of search results that should appear                          |
| Assign Game Product Format to Genres   | Yes            | This will assign work_type Product Format to the Genres field in Playnite    |
| Minimum Rating (Score 0)               | 3.8            | DLsite rating mapping to 0 Community Score in Playnite (0.0 - 5.0)           |
| Maximum Rating (Score 100)             | 5.0            | DLsite rating mapping to 100 Community Score in Playnite (0.0 - 5.0)         |
| Enable Automatic VPNGate Proxy         | No             | Bypasses region-locked DLsite products using a Japanese VPNGate node         |
| Enable Manual Proxy                    | No             | Routes requests through a manual proxy server to bypass geoblocking          |
| Proxy Type                             | HTTP           | Proxy protocol (`HTTP`, `HTTPS`, `Socks4`, `Socks5`)                         |
| Hostname                               | Empty          | Hostname or IP address of the proxy server                                   |
| Port                                   | 8080           | Port number of the proxy server (1-65535)                                    |
| Username (optional)                    | Empty          | Username for proxy authentication                                            |
| Password (optional)                    | Empty          | Password for proxy authentication                                            |

## Development

Metadata comes from the JSON API DLsite's own pages use (`/api/product/{site}/fetchProduct/{id}`), which is already
localized and exposes credits, age rating and series as structured fields. If that call fails, the same data is read
from the payload embedded in the work page. Only the game search still reads a server-rendered page.

The tests run against responses recorded from DLsite, so they work offline:

```
msbuild source/DLsiteMetadata.sln /restore
dotnet vstest tests/DLsiteMetadata.Tests/bin/Debug/DLsiteMetadata.Tests.dll
```

Set `DLSITE_LIVE_TESTS=1` to also run the tests that call the real DLsite (a weekly CI job does this to spot changes
on DLsite's side). Two scripts in `tools/` help maintaining the project:

- `record_fixtures.py` re-records the fixtures in `tests/DLsiteMetadata.Tests/Fixtures`.
- `generate_language_names.py` regenerates `SupportedLanguageNames.cs`, the localized language names the API lacks.

## Roadmap

- [x] Add the possibility to fetch metadata from every category at once
- [x] Fetch a game by its work ID instead of the full URL
- [x] Add proxy support (HTTP, HTTPS, SOCKS4, SOCKS5) for geoblocked regions
- [x] Add tests
- [ ] Automatic .pext packaging at every release

## Acknowledgments

* [erri120's Playnite.Extensions](https://github.com/erri120/Playnite.Extensions)
* [Mysterken's DLsiteMetadata](https://github.com/Mysterken/DLsiteMetadata)
