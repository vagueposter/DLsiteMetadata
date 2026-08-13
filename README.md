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

### Proxy Configuration

For geoblocked results, you can route metadata and search requests through a proxy server:

- **Supported Protocols:** HTTP, HTTPS, SOCKS4 (including SOCKS4a for domain resolution), and SOCKS5.
- **Authentication:** Supports optional Username and Password authentication.

To configure, open the plugin settings in Playnite, check **Enable Proxy**, select your proxy type, and enter the hostname and port.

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
| Enable Proxy                           | No             | Routes requests through a proxy server to bypass geoblocking                 |
| Proxy Type                             | HTTP           | Proxy protocol (`HTTP`, `HTTPS`, `Socks4`, `Socks5`)                         |
| Hostname                               | Empty          | Hostname or IP address of the proxy server                                   |
| Port                                   | 8080           | Port number of the proxy server (1-65535)                                    |
| Username (optional)                    | Empty          | Username for proxy authentication                                            |
| Password (optional)                    | Empty          | Password for proxy authentication                                            |

## Roadmap

- [x] Add the possibility to fetch metadata from every category at once
- [x] Fetch a game by its work ID instead of the full URL
- [x] Add proxy support (HTTP, HTTPS, SOCKS4, SOCKS5) for geoblocked regions
- [ ] Automatic .pext packaging at every release
- [ ] Add tests

## Acknowledgments

* [erri120's Playnite.Extensions](https://github.com/erri120/Playnite.Extensions)
