# Single sign-on

People can sign in with the account that they already have in your organisation, through
[Keycloak](https://www.keycloak.org) or another OpenID Connect provider. The provider then decides who gets in and with
which role. It is off at first, and without it the application works alone with its own accounts and passwords.

## Settings

| Setting | Meaning |
|---|---|
| `OIDC_ISSUER` | The address of the provider, such as `https://auth.example.com/realms/company`. Turns single sign-on on |
| `OIDC_CLIENT_ID` | The name of this application at the provider. Default `security-audit-toolkit` |
| `OIDC_CLIENT_SECRET` or `OIDC_CLIENT_SECRET_FILE` | The secret of the client, or a file that has it |
| `PUBLIC_URL` | The address where people open this application, such as `https://audit.example.com` |
| `OIDC_ORGANIZATION` | The name of the organisation that the roles are for. If there is none with that name, the first person who signs in with the role `admin` makes it |
| `OIDC_PROVIDER_NAME` | The name on the sign-in button, such as `Company account` |
| `AUTH_LOCAL_LOGIN` | `false` turns passwords off: the sign-in page goes straight to the provider. Default `true`: both ways work, but a person who signs in through the provider for the first time [loses the local password](#accounts-that-are-already-here) |
| `OIDC_ALLOW_HTTP` | `true` accepts a provider without https, only for a closed test network. Addresses under `localhost` work without it |

If only some of the settings are there, the application does not start and tells what is missing. Without
`OIDC_ORGANIZATION` the roles are for the only organisation. If there are several, the setting is required.

The application connects to the provider itself, also in a private network. With `compose.https.yaml` it has no way out of
its networks: add `compose.webhooks.yaml`, which gives it one.

## Example with Keycloak

Tested with Keycloak 26. In your realm:

1. *Clients → Create client*: type OpenID Connect, client ID `security-audit-toolkit`. Turn *Client authentication* on and
   leave only *Standard flow* chosen.
2. *Valid redirect URIs*: `https://audit.example.com/auth/oidc/callback`. *Valid post logout redirect URIs*:
   `https://audit.example.com/`.
3. In the settings of the client, under *Logout settings*, turn *Front channel logout* off, and give *Backchannel logout
   URL*: `https://audit.example.com/auth/oidc/backchannel-logout`, or the address of the application inside your own network.
   *Backchannel logout session required* stays on.
4. *Roles* of the client: make `viewer`, `contributor`, `auditor`, `admin` and `platform-admin`. Give them to people, or
   better to groups.
5. *Client scopes → roles → Mappers → client roles*: turn *Add to ID token* on. The application reads the roles from the ID
   token, from the claim `resource_access.security-audit-toolkit.roles`.
6. Copy the secret from *Credentials* to `.env`:

```bash
OIDC_ISSUER=https://auth.example.com/realms/company
OIDC_CLIENT_SECRET=...
OIDC_ORGANIZATION=Example Company
PUBLIC_URL=https://audit.example.com
```

Another provider works when it puts the roles in the same claim.

## Roles

| Role at the provider | Here |
|---|---|
| `viewer` | Read-only viewer |
| `contributor` | Contributor |
| `auditor` | Auditor |
| `admin` | Organisation administrator |
| `platform-admin` | Platform administrator: the organisations and accounts of the installation |

- The strongest role counts, and `platform-admin` is added to it. Without any of these the person does not get in.
- The name and the rights are updated at every sign-in, so a change that is made here lasts until the next
  one. To take the rights away at once, end the sessions of the person at the provider or close the account here.
- The roles concern the one organisation of the setting. In other organisations the platform administrator gives the roles
  here, and single sign-on leaves them alone.

## Accounts that are already here

An account with the same address is connected to the person at the first sign-in, if the provider says that the address is
verified. **Its local password ends then**, with the password links, the two-step sign-in and the open sessions, because
somebody else may have made the account and know the password. The work and the import tokens stay, and the log has a line
about it. If the person still needs a password here, a platform administrator can give a new link. If the address is not
verified, signing in is refused.

A connected account takes a new address from the provider only when it is verified; otherwise the person gets in and the
account keeps the earlier one. If another person of the provider later has the verified address of an account, the account
goes to them, and its earlier sessions, password and links end in the same way.

The right of the platform administrator comes from the provider too: give yourself `platform-admin` there **before you sign in**
that way with your present account.

## Two-step sign-in

For the people of single sign-on it is the provider's matter: require the second step there (in Keycloak under
*Authentication*). The application asks nothing more. For those who sign in with a password here, two-step sign-in works as
before.

## Signing out

Signing out here signs out at the provider too, and so in the other applications that use it. When the person signs out in
another one, or an administrator ends the sessions at the provider, the sessions here end at once, if the backchannel
address of step 3 is in place. Otherwise they end after 8 hours without use.

## If it does not work

- **"You do not have access"**: the person has no role of this client, or the roles are not in the ID token (step 5).
- **"Signing in did not succeed"**: the log has the reason in short. Usual ones are a wrong secret, a wrong clock, and an
  `OIDC_ISSUER` that is not exactly the issuer that the provider gives.
- **"The sign-in service does not answer"**: the application cannot reach `OIDC_ISSUER`, or does not trust its certificate.

## If the provider is lost

Whoever keeps the server always gets in, also when every platform administrator uses single sign-on:

1. Set `AUTH_LOCAL_LOGIN=true` in `.env`, if it is `false`, and start the application again: `docker compose up -d --wait`.
2. Make a password link for a platform administrator, open it and choose a password:

```bash
docker compose run --rm app --recover admin@example.com
```

If the provider had given `platform-admin` to nobody, there is no such account. Then the page of the first administrator is
open again, and it asks for the setup code that is in `SETUP_CODE` or in the log of the application.

## Import tokens

Import tokens for scheduled jobs work as before, whichever way people sign in.
