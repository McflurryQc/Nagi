# Nagi 凪

A calm, controller-first fullscreen theme for [Playnite](https://playnite.link).

*Nagi* (凪) is the calm when the wind drops and the sea goes smooth.

Nagi has two parts:

- **Nagi**, the fullscreen theme.
- **Nagi Core**, a Playnite add-on that drives it.

Windows, Playnite 10 or later. Work in progress.

## Vibepollo streaming

Verified with Vibepollo 2.18.9.

In Vibepollo's **Clients → API Tokens**, create a token limited to
`GET /api/clients/list`. In Playnite desktop, open **Add-ons → Generic →
Nagi Core**, enter the token and your local HTTPS port (47990 by default),
then choose **Test connection**. If Vibepollo uses a self-signed certificate,
compare the SHA-256 fingerprint shown by Nagi with your host certificate.
Confirm the match, test again, and save.

In Nagi fullscreen, open **Nagi settings → Streaming**. Connect once
from Moonlight to add a device. Choose **Stream look** to enable Performance
mode for that device, or change its **Cover size** in Library. The overrides
apply only while that device is the sole connected client and Nagi can read
the host.

## License

MIT. See `LICENSE`, and `NOTICE.md` for bundled third-party work.
