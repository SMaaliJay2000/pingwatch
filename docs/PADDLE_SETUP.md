# Paddle sandbox setup

How to test billing on your own computer with a Paddle **sandbox** (test) account. No real money
moves, and the sandbox rejects real cards.

Dashboard menu names come from Paddle's documentation as of 30 November 2026. They haven't been
clicked through for this project, so a menu may be named slightly differently.

Without these settings the app still works. The billing page just says billing isn't set up.

## Keep secrets safe

| Value | Looks like | Secret? | Where it goes |
|---|---|---|---|
| API key | `pdl_sdbx_apikey_...` | **Yes** | .NET user secrets |
| Webhook secret key | `pdl_ntfset_...` | **Yes** | .NET user secrets |
| Price ids (four) | `pri_...` | No | .NET user secrets |
| Client-side token | `test_...` | No, it's made to be public | `web/.env.local` |

Never commit the secret values or paste them into chats, tickets or screenshots. User secrets are
stored outside the repository, in your Windows profile
(`%APPDATA%\Microsoft\UserSecrets`). They are **not encrypted**.

## Before you start

- The app runs locally as described in the [README](../Readme.md), and you can log in.
- The database has the billing migration. From the repository root:

```powershell
dotnet ef database update -p backend/src/PingWatch.Infrastructure -s backend/src/PingWatch.Api
```

## 1. Create the sandbox account

1. Open the [sandbox sign-up page](https://sandbox-vendors.paddle.com/signup).
2. Enter your details, then confirm your email address.

A sandbox account is separate from a live account and needs no business verification.

## 2. Create the products and prices

1. Go to **Paddle > Catalog > Products** and click **New product**.
2. Name it `PingWatch Starter`. For the tax category, choose **SaaS** (`saas`), then save.
3. Under **Prices**, click **New price**, and add two recurring prices:

| Product | Billing period | Price (USD) |
|---|---|---|
| PingWatch Starter | Monthly | 9.00 |
| PingWatch Starter | Annually | 90.00 |
| PingWatch Pro | Monthly | 29.00 |
| PingWatch Pro | Annually | 290.00 |

4. Create the `PingWatch Pro` product the same way.
5. For each of the four prices, use the menu next to it and choose **Copy ID**. Note which `pri_...`
   id belongs to which price. The app refuses to start if two of them are the same.

Don't add a free trial. The app treats a trial as a paid plan, but the billing page doesn't
mention trials.

## 3. Create the API key and client-side token

Both are under **Paddle > My account > Settings > Authentication** (sandbox).

**API key**

1. Click **New API key** and give it a name such as `PingWatch local`.
2. Select only these permissions:

| Permission | Used for |
|---|---|
| Transaction: Write | Starting a checkout |
| Subscription: Read | Showing the price of a plan change |
| Subscription: Write | Changing a plan |
| Customer portal session: Write | The **Manage subscription** button |

3. Save, then copy the key.

**Client-side token**

1. Open the **Client-side tokens** tab and click **New client-side token**.
2. Save, then copy the token. It starts with `test_`.

## 4. Set the default payment link

Paddle won't create a checkout until this is set.

1. Open [sandbox checkout settings](https://sandbox-vendors.paddle.com/checkout-settings)
   (**Paddle > Checkout > Checkout configuration**).
2. Set **Default payment link** to `http://localhost:5173/pay`, then save.

Paddle's documentation isn't consistent about `localhost` here. If it rejects the address, try
`https://localhost:5173/pay`. The **Subscribe** button doesn't depend on it, because the billing
page opens the checkout itself. The link is used by Paddle's own payment links and emails, such
as a request to update a card.

## 5. Receive webhooks on your computer

A plan only changes when Paddle's webhook reaches the API, and Paddle can't reach `localhost`.
Paddle's documentation suggests the [Hookdeck CLI](https://hookdeck.com/docs/cli), a third-party
service that gives you a public address and forwards what it receives to your computer.
Sandbox webhook data passes through Hookdeck's servers.

Install it once (this installs a global npm package; Hookdeck also supports Scoop):

```powershell
npm install hookdeck-cli -g
```

Run it in its own terminal and leave it open while you test:

```powershell
hookdeck listen 5080 paddle --path /api/v1/billing/webhook
```

It prints a public **Event URL**. Without `hookdeck login` it uses a temporary guest account,
which keeps no delivery history, and the address may not be the same next time. If the address
changes, update the destination in Paddle.

Then in Paddle:

1. Go to **Paddle > Events > Notifications** and click **New destination**.
2. Set **Notification type** to **URL** and paste Hookdeck's Event URL.
3. Select all the **subscription** events: `activated`, `canceled`, `created`, `past_due`,
   `paused`, `resumed`, `trialing` and `updated`. Also select `imported` if it's listed.
   Other events aren't needed.
4. Save, open the destination again, and copy its **Secret key**.

Anyone who knows the Event URL can send requests to your local webhook endpoint. The API rejects
anything without a valid signature. Stop Hookdeck when you finish testing.

## 6. Add the .NET user secrets

Run these from the repository root. Replace each `<...>`, including the `<` and `>`, and keep the
single quotes. User secrets are only read when the API runs in the **Development** environment,
which `dotnet run` uses by default here.

Environment:

```powershell
dotnet user-secrets set 'Paddle:Environment' 'sandbox' --project backend/src/PingWatch.Api
```

API key:

```powershell
dotnet user-secrets set 'Paddle:ApiKey' '<sandbox API key>' --project backend/src/PingWatch.Api
```

Webhook secret key:

```powershell
dotnet user-secrets set 'Paddle:WebhookSecret' '<destination secret key>' --project backend/src/PingWatch.Api
```

Starter, monthly:

```powershell
dotnet user-secrets set 'Paddle:Prices:StarterMonthly' '<price id>' --project backend/src/PingWatch.Api
```

Starter, yearly:

```powershell
dotnet user-secrets set 'Paddle:Prices:StarterYearly' '<price id>' --project backend/src/PingWatch.Api
```

Pro, monthly:

```powershell
dotnet user-secrets set 'Paddle:Prices:ProMonthly' '<price id>' --project backend/src/PingWatch.Api
```

Pro, yearly:

```powershell
dotnet user-secrets set 'Paddle:Prices:ProYearly' '<price id>' --project backend/src/PingWatch.Api
```

The commands you type, secrets included, stay in your PowerShell history. If other people use
your computer, edit the secrets file in your editor instead, or clear the history.

### Managing the secrets

To see what is set. **This prints the secrets**, so don't share the output:

```powershell
dotnet user-secrets list --project backend/src/PingWatch.Api
```

To switch billing off again, remove **both** of these. With only one removed, the API refuses to
start because Paddle is partly configured.

```powershell
dotnet user-secrets remove 'Paddle:ApiKey' --project backend/src/PingWatch.Api
```

```powershell
dotnet user-secrets remove 'Paddle:WebhookSecret' --project backend/src/PingWatch.Api
```

Don't use `dotnet user-secrets clear`: it also removes `Jwt:SigningKey`, which the API needs.

On a server, use environment variables instead, with two underscores in place of each colon, for
example `Paddle__ApiKey` and `Paddle__Prices__ProMonthly`. Live accounts need their own key,
secret, token and price ids, with `Paddle:Environment` set to `production`.

## 7. Add the client-side token to the web app

Create the file `web/.env.local` with this line. Git ignores the file.

```text
VITE_PADDLE_CLIENT_TOKEN=test_your_client_side_token
```

## 8. Start everything

Restart the API and web app so they read the new settings. Run each in its own terminal, with
Hookdeck still running:

```powershell
docker compose up -d postgres mailpit
```

```powershell
dotnet run --project backend/src/PingWatch.Api
```

```powershell
dotnet run --project backend/src/PingWatch.Worker
```

```powershell
npm --prefix web run dev
```

Open `http://localhost:5173/app/billing`. There should be no "isn't set up" notice, and the
**Subscribe** buttons should be enabled.

## 9. Test it

Use a [sandbox test card](https://developer.paddle.com/sdks/sandbox/) with any cardholder name and
a future expiry date. Paddle's test card page has the current list. Sandbox emails go to addresses
on your Paddle account's domain. Others are forwarded to your account's main email.

| Card number | Behaviour |
|---|---|
| `4242 4242 4242 4242` | Succeeds, without 3D Secure |
| `4000 0038 0000 0446` | Succeeds after 3D Secure |
| `4000 0000 0000 0002` | Declined |
| `4000 0027 6000 3184` | Succeeds first, then declines |

Work through these in order:

- [ ] **Declined card:** subscribe with the declined card. The plan stays Free.
- [ ] **Subscribe:** buy Starter, monthly, with `4242 4242 4242 4242`. The page shows it's waiting,
      then says you're on Starter. Hookdeck's terminal shows a `200` response.
- [ ] **Change plan:** choose **Switch to Pro**. Note the price shown, confirm, and check that
      Paddle charged that amount.
- [ ] **Customer portal:** **Manage subscription** opens Paddle's portal.
- [ ] **Cancel:** cancel in the portal. If it cancels at the end of the period, the billing page
      shows the end date and keeps the plan.
- [ ] **Downgrade:** with more than 5 active monitors, make the cancellation take effect now, if
      the sandbox dashboard offers that. The account becomes Free, the newest monitors over 5
      are paused, and none are deleted.
- [ ] **Failed change:** with a second PingWatch account (or once the first subscription has
      ended), subscribe with `4000 0027 6000 3184`, then try switching to a more expensive plan.
      The change should be refused, with the plan unchanged.
- [ ] **Replayed webhook:** wait more than 5 minutes after a successful delivery, then replay that
      notification **from Paddle** (its notification log, if the dashboard offers replay). The
      API should answer `200` and change nothing.

About the last check: the API rejects signatures more than 5 minutes old, and assumes Paddle
signs each delivery again. A `200` supports that for replays. It doesn't prove it for Paddle's
automatic retries, so confirm that with Paddle before going live. A `401` means the assumption
is wrong and the time limit in `PaddleSignature.cs` has to change. A replay made **inside
Hookdeck** resends the old signature, so after 5 minutes a `401` is expected there.

This setup also can't test Paddle's automatic retries properly: Paddle delivers to Hookdeck, so
what it sees may not be your API's answer.

## Troubleshooting

The API's terminal usually says what went wrong.

| What you see | Likely cause and fix |
|---|---|
| API won't start: `Paddle is partly configured. Also set: ...` | Add the settings it names. |
| API won't start: `Paddle:Environment must be sandbox or production` | Set `Paddle:Environment` to `sandbox`. |
| API won't start: `Paddle:Prices must be four different price ids` | Two settings have the same id. |
| Billing page: **Billing isn't set up on this server** | The key and secret aren't set, the API wasn't restarted, or it isn't running in Development. |
| Billing page: **Checkout isn't set up in this web app** | Check `web/.env.local`, then restart the web app. |
| **Couldn't load the checkout** | An ad blocker or network problem is blocking `cdn.paddle.com`. |
| **Couldn't start the checkout** | Find `Paddle answered ...` in the API log. `transaction_default_checkout_url_not_set` means step 4 is missing. For a 401 or 403, check the API key, its permissions, and that it's a sandbox key. |
| Checkout window says **Something went wrong** | Check the default payment link (step 4), and that the token is a sandbox `test_` token. |
| Paid, but the page keeps **waiting for Paddle** | The webhook didn't get through. Check that Hookdeck is running and Paddle's destination has its current Event URL. Don't pay again. |
| Webhook answered `401` | `Paddle:WebhookSecret` isn't this destination's secret key, or the delivery is an old one resent by Hookdeck. Also check your computer's clock. |
| Webhook answered `503` | The API has no Paddle key and secret. |
| Webhook answered `500`, log says `has none of the configured prices` | A price id setting doesn't match the price you bought. |
| Webhook answered `409`, log says another subscription `is live too` | The account has two subscriptions. Cancel the extra one in the sandbox. |
| Webhook answered `200`, but the plan didn't change, log says `No account for subscription` | The subscription wasn't started from this app's checkout, or the app's encryption keys changed since. |

After fixing a failed webhook, send it again from Hookdeck within 5 minutes, or replay it from
Paddle.

## Sources

- [Paddle sandbox and test cards](https://developer.paddle.com/sdks/sandbox/)
- [Create products and prices](https://developer.paddle.com/build/products/create-products-prices/)
- [API keys and permissions](https://developer.paddle.com/api-reference/about/permissions/)
- [Default payment link](https://developer.paddle.com/build/transactions/default-payment-link/)
- [Notification destinations](https://developer.paddle.com/webhooks/about/notification-destinations/)
- [Replay a notification](https://developer.paddle.com/api-reference/notifications/replay-notification/)
- [Hookdeck CLI](https://github.com/hookdeck/hookdeck-cli)
