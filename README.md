# Jularr

Your own media server for films, series, anime, music, books and games, with requests and automatic downloads built in.

![Jularr home page](docs/screenshots/hero.png)

## What it does

- **One place for everything you enjoy.** Watch films and series, listen to music, read books and play games from the same library and the same account.
- **Ask for it, and it arrives.** Family and friends request a title; you approve it, and Jularr finds it, downloads it, names it and adds it to the library.
- **Downloads that manage themselves.** Searching, queueing, retrying, importing and cleaning up run in the background. You see what is wanted, what is downloading and what failed.
- **Made for the couch and the pocket.** The web app adapts to phones, tablets and big screens, and there are Android phone and Android TV apps. Playback continues where you stopped, on every device.
- **Read and listen.** An e-book reader with spoken text, voices that run in your own browser, and optional translation of book pages through a private model of your choice.
- **Yours alone.** Accounts and profiles for the household, sign-in with Plex if you like, automatic backups, and everything stored on your own hardware.

## Screenshots

| Library | Details |
|---|---|
| ![Library](docs/screenshots/library.png) | ![Details](docs/screenshots/details.png) |
| **Admin dashboard** | **Downloads** |
| ![Admin dashboard](docs/screenshots/admin.png) | ![Downloads](docs/screenshots/downloads.png) |

On a phone, and in the dark:

| Home | Details | Dark mode |
|---|---|---|
| ![Home on a phone](docs/screenshots/phone-discover.png) | ![Details on a phone](docs/screenshots/phone-details.png) | ![Home in dark mode](docs/screenshots/hero-dark.png) |

Pictures that come from outside the app are left out of these screenshots.

## Install

You need Docker with Compose, and a folder for your media. Save this as `compose.yaml`:

```yaml
services:
  postgres:
    image: postgres:18
    restart: unless-stopped
    environment:
      POSTGRES_DB: jularr
      POSTGRES_USER: jularr
      POSTGRES_PASSWORD: change-me
    volumes:
      - jularr-postgres:/var/lib/postgresql
    healthcheck:
      test: ["CMD-SHELL", "pg_isready -U jularr -d jularr"]
      interval: 5s
      timeout: 5s
      retries: 20

  jularr:
    image: ghcr.io/juloc/jularr:<version>
    restart: unless-stopped
    depends_on:
      postgres:
        condition: service_healthy
    environment:
      JULARR_DB: Host=postgres;Database=jularr;Username=jularr;Password=change-me
    ports:
      - "8097:8080"
    volumes:
      - jularr-data:/data
      - /srv/media:/media

volumes:
  jularr-data:
  jularr-postgres:
```

1. Replace both `change-me` with the same long, random password.
2. Replace `<version>` with the newest number on the [releases page](https://github.com/Juloc/Jularr/releases), for example `1.2.3` (without the `v`).
3. Replace `/srv/media` with the folder that holds, or will hold, your media.
4. Run `docker compose up -d`.
5. Open `http://localhost:8097` (or `http://your-server.example.com:8097`) and create the first account. It becomes the owner.

Everything works without further settings. Put a reverse proxy with HTTPS in front before you expose Jularr to the internet.

## Documentation

- [Operation](docs/OPERATIONS.md): Compose options, sources behind a browser check, sign-in with Plex, shared text catalog, reader, voices and translation, backups and updates (in German).
- [Architecture](docs/ARCHITECTURE.md): how the host, backend and integrations fit together (in German).
- [Development](docs/DEVELOPMENT.md): building, testing, migrations and releases.
- [Decisions](docs/DECISIONS.md), [lessons](docs/LESSONS.md) and the [current state](docs/STATE.md).
