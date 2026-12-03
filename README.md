<div align="center">

<img src=".github/assets/plugin-logo.svg" alt="GoPay for nopCommerce" width="240">

# GoPay payment plugin for nopCommerce

Lets a nopCommerce shop take card, bank transfer, Apple Pay and Google Pay payments<br>
through the [GoPay](https://www.gopay.com) payment gateway.

[![Build](https://img.shields.io/github/actions/workflow/status/SUMA-CZ/gopay-plugin-for-nopcommerce/build.yml?branch=main&style=flat-square&label=build)](https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce/actions/workflows/build.yml)
![nopCommerce 5.00](https://img.shields.io/badge/nopCommerce-5.00-40bdd7?style=flat-square)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4?style=flat-square)
[![GoPay API v4](https://img.shields.io/badge/GoPay%20API-v4-1899d6?style=flat-square)](#requirements)
[![Licence MIT](https://img.shields.io/badge/licence-MIT-2f4049?style=flat-square)](LICENSE)

[Installation](#installation) · [Configuration](#configuration) · [Troubleshooting](#troubleshooting) · [Changelog](CHANGELOG.md) · [Issues](https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce/issues)

</div>

---

## Features

- **All methods of your GoPay account** – card, bank transfer, Apple Pay, Google Pay. Card data never reaches the shop.
- **Reliable order status** – an order is marked as paid even when the customer never returns to the shop.
- **Pay again** – customers can retry an unpaid order.
- **Refunds in the admin** – full and partial, with nopCommerce's own buttons.
- **Multi-currency** – charge the customer's currency, or fall back to one you choose.
- **Alerts** – system log, e-mail or SMS when something needs a person.
- **Quick setup** – six guided steps and a checklist of what is missing.
- **Multi-store** – settings can be overridden per store.
- **English and Czech** out of the box.

Bugs and questions: [GitHub issues](https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce/issues).
Security problems: see [SECURITY.md](SECURITY.md). Changes between versions: [CHANGELOG.md](CHANGELOG.md).

## Contents

- [What it does](#what-it-does)
- [Requirements](#requirements)
- [Installation](#installation)
- [GoPay account setup](#gopay-account-setup)
- [Configuration](#configuration)
- [How orders and payments behave](#how-orders-and-payments-behave)
- [Refunds](#refunds)
- [Alerts](#alerts)
- [The schedule task](#the-schedule-task)
- [Several stores](#several-stores)
- [Data sent to GoPay](#data-sent-to-gopay)
- [Known limits](#known-limits)
- [Troubleshooting](#troubleshooting)
- [Build and test](#build-and-test)

## What it does

- Adds one payment option to checkout, in multi-step and in one-page checkout. After confirming the order the
  customer is redirected to GoPay's hosted gateway and chooses the payment method there (card, bank transfer,
  Apple Pay, Google Pay and whatever else is enabled in the GoPay account).
- Marks the order as paid when GoPay confirms the payment, whether or not the customer returns to the shop.
- Lets the customer pay an unpaid order again.
- Refunds, full and partial, with nopCommerce's standard buttons.
- Charges in the customer's currency, or in one fallback currency when the customer's currency is not accepted.
- Alerts the merchant when a person has to act: system log, e-mail, SMS.
- Admin: configuration page with a checklist, a quick setup in six steps, a "GoPay technical details" page, a
  "GoPay payments" block on the order page.
- Settings can be overridden per store.

Card data never reaches the shop.

## Requirements

- nopCommerce 5.00.
- A GoPay account with credentials for Payments API v4: GoID, Client ID and Client Secret. The test environment
  (sandbox) and production each have their own three values.
- GoPay has to grant these permissions (scopes) to the credentials:

  | Permission | Needed for |
  | --- | --- |
  | `payment:read` | checking the state of a payment; without it no order is marked as paid |
  | `payment:write` | creating, cancelling and refunding payments |
  | `event:read` | reading the event log |
  | `shared:read` | reading the keys webhooks are signed with; only webhooks need it |

- The store URL (Configuration → Stores) is HTTPS and reachable from the internet. GoPay refuses a return address
  that is not HTTPS in production, and its notifications need an address it can reach.
- The shop's server can reach the URL of its first store. nopCommerce starts schedule tasks that way, see
  [The schedule task](#the-schedule-task).
- Database: the plugin uses nopCommerce's own data layer only. It was developed on PostgreSQL. On SQL Server and
  MySQL the following was run: install from the zip, credentials check, creating a payment, the return page, the
  schedule task and the admin pages. A paid payment and a refund were run on PostgreSQL only.

## Installation

Both ways give the same plugin.

### From the release zip

1. Download `Payments.GoPay-<version>.zip` from the
   [releases](https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce/releases).
2. In nopCommerce admin open Configuration → Local plugins and use "Upload plugin or theme".
3. Find the plugin in the list ("GoPay", system name `Payments.GoPay`), click Install and restart the
   application when admin asks for it.

### From source

1. Place this repository below nopCommerce's `src/Plugins`, for example as a git submodule:

   ```sh
   git submodule add https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce.git src/Plugins/gopay
   ```

2. Build the plugin project. The build also builds the nopCommerce projects it references.

   ```sh
   dotnet build src/Plugins/gopay/Nop.Plugin.Payments.GoPay/Nop.Plugin.Payments.GoPay.csproj -c Release
   ```

   The project finds nopCommerce's `src` folder by walking up to `NopCommerce.sln`. Anywhere else, pass
   `-p:NopSrcDir=<path to src>`. The output goes to `src/Presentation/Nop.Web/Plugins/Payments.GoPay`.
3. Start the shop, open Configuration → Local plugins, click Install and restart the application.

### What installing does

- Adds the settings, the texts (English for every language, Czech for a language with the SEO code `cs`), the
  message template `GoPay.Alert`, the schedule task "Read event log (GoPay plugin)" and seven database tables.
- Activates the plugin as a widget. It needs that for the notice about the fallback currency on the confirm step
  and for the block on the admin order page. It is not shown in the list of widgets.
- Does not activate the payment option. That is the merchant's step: Configuration → Payment methods.

### Updating

Install the newer version the same way and restart. Settings, texts and payment records are kept. An update adds
texts that are missing and never overwrites existing ones, so a changed default text does not reach a shop that
already has the old one. Such changes are listed in the changelog.

nopCommerce keeps the limits of a plugin to stores and customer roles and its display order in the folder of the
plugin, and an upload replaces that folder. They are lost with an update of any plugin. If a limit keeps customers
from the test gateway, deactivate the payment option before the update, and set the limit again after the restart.

The name of the payment option is kept. The name of each language is a text. The standard "Friendly name" is in
`plugin.json` in the same folder; the plugin keeps a copy of it whenever it is saved in the "Edit" window or in the
list of payment methods, and writes it back during the update. Uploading the same version again runs no update and
leaves the name of the zip until the next update.

### Uninstalling

Uninstalling removes the settings, the texts, the message template, the schedule task and the activation as a
payment method and widget. Orders and their notes are not touched.

The plugin's tables are kept, so that a reinstall still knows the payments. To remove them as well, run this
after uninstalling.

SQL Server and MySQL:

```sql
DROP TABLE GoPayPayment;
DROP TABLE GoPayRefund;
DROP TABLE GoPayClaim;
DROP TABLE GoPayEvent;
DROP TABLE GoPayAccountState;
DROP TABLE GoPayExchange;
DROP TABLE GoPayAlert;
```

PostgreSQL (the names are case-sensitive there):

```sql
DROP TABLE "GoPayPayment", "GoPayRefund", "GoPayClaim", "GoPayEvent", "GoPayAccountState", "GoPayExchange",
    "GoPayAlert";
```

## GoPay account setup

These things are done at GoPay, not in the plugin.

- **Credentials.** GoPay gives every e-shop a GoID, a Client ID and a Client Secret. GoPay sends them by e-mail, or
  your GoPay representative gives them to you. If you do not have them, ask GoPay's integration support
  (`integration@gopay.com`). The sandbox has values of its own.
- **Payment methods.** The gateway offers every method that is enabled for the e-shop in the GoPay account. To stop
  offering a method, switch it off at GoPay (Settings → Payment methods). The plugin has no setting for it, because
  API v4 gives the shop no say in it.
- **Gateway language.** Chosen by GoPay. The shop cannot set it.
- **Apple Pay and Google Pay.** Google Pay works on the gateway without any action. Apple Pay has to be activated in
  the GoPay account (Settings → Payment methods). In the test environment Apple Pay works only on an Apple device
  signed in with an Apple sandbox tester account.
- **Currencies.** GoPay's API cannot tell the plugin which currencies your contract covers. Ask GoPay and tick only
  those in the plugin.
- **Webhooks (optional).** GoPay switches them on by request. Send GoPay's integration support the webhook address
  and the event types. Both are shown, ready to copy, in the Advanced part of the configuration page and in step 5
  of the quick setup:
  - address: `<store URL>/Plugins/GoPay/Webhook`
  - event types: `payments.paid`, `payments.canceled`, `payments.timeouted`, `refunds.succeeded`, `refunds.failed`
- **Your obligations towards GoPay.** The contract, GoPay's logos and the legal texts on the shop are the merchant's
  matter. The plugin does not handle them.

## Configuration

Every admin page of the plugin needs the nopCommerce permission to manage payment methods.

Open Configuration → Payment methods → "GoPay" → Configure.

### Quick setup

A plugin that is not set up yet shows a "Start quick setup" button at the top of the configuration page. Later the
link reads "Repeat quick setup". The six steps:

1. Environment and credentials. The credentials are checked with GoPay on save.
2. Currencies.
3. Checkout: logo, payment method logos, and where to change the name and the description.
4. Alerts.
5. Things done at GoPay: payment methods, Apple Pay, webhook address and event types.
6. Result: the checklist, a link to the list of payment methods to activate the option and, in the test environment,
   how to make a test payment with [GoPay's test cards](https://help.gopay.com/en/articles/16847061-making-payments-in-the-test-environment).

The quick setup can be left at any step. What was saved stays saved. It has no setting of its own: everything can
also be set on the configuration page.

### Settings

| Part | Setting | Default | Notes |
| --- | --- | --- | --- |
| Connection | Environment | Test | Test or Production. In the test environment no money is charged, yet the shop marks the orders as paid |
| Connection | GoID, Client ID, Client Secret (test environment) | empty | |
| Connection | GoID, Client ID, Client Secret (production environment) | empty | Kept next to the test set, so switching needs no retyping |
| Checkout | Logo in checkout | Neutral card-payment logo | Also: GoPay logo, No logo. Both logos are shipped with the plugin |
| Checkout | Payment method logos | Visa, Mastercard | Also: Maestro, Apple Pay, Google Pay, Bank transfer. Shown under the description of the option, see [Payment method logos](#payment-method-logos) |
| Currencies | Accepted currencies | none | CZK, EUR, PLN, USD, GBP, HUF, RON. The plugin never charges in a currency that is not ticked |
| Currencies | When the customer shops in a currency that is not accepted | Do not offer this payment option | Or: Charge the fallback currency |
| Currencies | Fallback currency | none | One of the accepted currencies |
| Alerts | Send alerts by e-mail | on | |
| Alerts | Alert e-mail address | empty | Empty: the address of the store's default e-mail account |
| Alerts | Send alerts by SMS | off | Needs an active SMS provider in the shop (Configuration → SMS providers) |
| Alerts | Alert phone number | empty | International format, for example +420123456789 |
| Advanced | Additional fee | 0 | Added to the order total when the customer chooses this option |
| Advanced | Additional fee as a percentage | off | Off: a fixed amount |
| Advanced | Debug log | off | Records the content of requests to GoPay, of its answers and of received notifications and webhooks |

Behaviour of the page:

- Saving checks the credentials with GoPay and says whether they were accepted, with GoPay's own answer. While GoPay
  has not accepted the credentials of the environment in use, the payment option is not offered.
- The Client Secret is never shown again and never sent back to the browser. A stored one is shown as "Hidden"; an empty
  field keeps it.
- The Advanced part also shows the webhook address and event types and the link to "GoPay technical details".

**Additional fee.** Charging customers a fee for a payment method may be against GoPay's terms and conditions. Check
them before you set a fee other than zero. You use the setting at your own risk. The plugin does not block it.

### Currencies

- A customer shopping in an accepted currency is charged in it.
- A customer shopping in any other currency either does not see the payment option ("Do not offer this payment
  option"), or is charged in the fallback currency ("Charge the fallback currency"). The amount is converted with
  the shop's own exchange rate at the moment the payment is created. The customer sees the currency and the amount
  before confirming the order. The order note records the currency, the amount and the rate.
- The fallback currency has to exist among the shop's currencies with an exchange rate. It does not have to be
  published.

Example: the shop sells in CZK and EUR, the GoPay contract covers EUR only, so only EUR is ticked. With "Do not
offer this payment option", customers shopping in CZK do not see the option. With EUR as the fallback currency they
pay the EUR equivalent.

### Texts

All texts are nopCommerce string resources, editable per language.

| Text | Where |
| --- | --- |
| Name of the payment option (default "GoPay") | Friendly name of the plugin: Configuration → Local plugins → Edit |
| Description under the name | Resource `Plugins.Payments.GoPay.PaymentMethodDescription` |
| Order description sent to GoPay ("Payment for order number: {0}") | Resource `Plugins.Payments.GoPay.Payment.Description` |
| Pages the customer sees after paying | Resources starting with `Plugins.Payments.GoPay.Pages.` |
| Alert e-mail | Message template `GoPay.Alert` |

The name of the option is "GoPay" by default. The description and the pages after paying do not mention GoPay. A
shop whose customers do not know GoPay can rename the option, for example to "Pay by card". In the "Edit" window, the
field of each language is the name customers see: checkout, order pages, e-mails, PDF invoices. The standard field is
the name in admin (plugins, payment methods, the admin order page), and customers see it in a language whose field is
empty. Change both. Both survive an update. Uninstalling removes the names of the languages; after a reinstall they
are "GoPay" again.

### Payment method logos

A row of small logos under the description of the payment option, in both checkout modes, visible without selecting
the option. Tick only methods that are active in your GoPay account: the customer chooses the method on GoPay's
gateway, and Apple Pay and bank transfers depend on the account. Clicking a logo selects the option.

- nopCommerce's list of payment options has no place for extra content. The plugin renders the row in the widget zone
  below the list and a small script moves it into the GoPay option. A theme that renders the list with other markup
  (no `<li>` around the radio button `paymentmethod` with the value `Payments.GoPay`) shows no row; nothing else
  changes.
- The SVG files are shipped with the plugin in `Content/payment-logos/`, nothing is loaded from elsewhere. They come
  from Shopify's [payment_icons](https://github.com/activemerchant/payment_icons) under the MIT license; the source of
  each file and the license are in `Content/payment-logos/NOTICE.txt`. The license covers the files, not the
  trademarks: show a brand only for a method you accept, under its owner's brand rules.
- The texts of the logos (alternative text and tooltip) are resources starting with
  `Plugins.Payments.GoPay.PaymentMethodLogos.`.

### Test environment and real customers

While the test environment is in use, a customer who pays lands on GoPay's test gateway and the order looks paid. To keep
real customers away, limit the plugin to an admin or test customer role until production is on (Configuration →
Local plugins → Edit → Limited to customer roles). nopCommerce respects that limit only when "Ignore ACL rules
(sitewide)" is switched off in the catalog settings. The checklist says whether it does.

### Checklist

The Status part of the configuration page shows a checklist. It is evaluated when the page opens and on "Check
again". Only then does it contact GoPay. Each item is OK, a warning or a problem, with a link to the place where it
is fixed. It covers:

- credentials filled in and accepted by GoPay; permissions granted by GoPay; stores that share a GoID with different
  credentials;
- the payment option active in nopCommerce; limits to stores, customer roles and countries; a role limit that
  nopCommerce ignores; the test environment offered to every customer;
- accepted currencies, shop currencies that are not accepted, the fallback currency and its exchange rate;
- store URLs that are not HTTPS;
- the schedule task: exists, is switched on, last successful run, last error of the event-log read;
- the last notification and the last webhook from GoPay; a refused webhook;
- nopCommerce's auto-cancel of unpaid orders with a delay shorter than GoPay's wait for a payment;
- nopCommerce's setting `AllowRePostingPayments`;
- alert channels that are switched on and cannot send;
- alerts raised in the last 7 days.

### Technical details

"GoPay technical details", linked from the Advanced part, is for developers and support. It shows:

- plugin version, GoPay documentation release, nopCommerce version, the state of the schedule task;
- for each environment with credentials: API address, GoID, Client ID, whether a Client Secret is stored, whether
  the credentials are accepted, the granted permissions, when access was obtained and when it runs out, the state of
  the event log, the last notification and webhook, the known signing keys, the last refused webhook;
- the return, notification and webhook addresses of each store;
- the last 50 exchanges with GoPay: time, kind, environment, request, status, duration, GoPay's error answer. With
  the debug log on, also the content, with secrets removed and contact data masked.

Buttons: "Test the connection", "Read the event log now", "Copy everything as text" (for a bug report). No secret is
shown or copied.

The record of exchanges is kept for 30 days and at most 20 000 rows. Recorded content is kept for 7 days.

## How orders and payments behave

### Paying

1. The customer picks the payment option and confirms the order. nopCommerce creates the order as unpaid.
2. The plugin creates a GoPay payment for the order and redirects the customer to the gateway. The amount comes from
   the stored order, never from the browser.
3. The customer pays on the gateway.
4. The plugin learns that the payment changed, asks GoPay for its state and marks the order as paid.

The payment option is offered only when the credentials of the environment in use are filled in and were accepted by
GoPay, there is a currency to charge, and the cart has no recurring product. The credentials and the currency are
looked at again when the customer confirms the order: an order that could not be paid is not placed.

If the payment cannot be created, the order stays unpaid, the customer sees the "Payment failed" page with a "Pay
again" button, and the order gets a note with the reason.

### How the plugin learns that a payment changed

| Signal | What it is | Needs |
| --- | --- | --- |
| Return | The customer's browser comes back to `<store URL>/Plugins/GoPay/Return` | nothing |
| Notification | GoPay's server calls `<store URL>/Plugins/GoPay/Notification` with the payment ID | the store URL reachable by GoPay |
| Event log | The schedule task reads GoPay's list of events, every 5 minutes by default | the schedule task switched on |
| Webhook | GoPay's server posts a signed event to `<store URL>/Plugins/GoPay/Webhook` | GoPay switches webhooks on by request |
| Order opened | The customer or an admin opens an order with an open payment, a paid payment that has not reached the order, or a requested refund; at most once a minute per payment | nothing |
| Button | "Check status with GoPay now" on the admin order page | nothing |

No signal is trusted on its own. Each one only makes the plugin ask GoPay for the current state of the payment. The
order is changed only by GoPay's answer, and only when the payment GoPay reports matches the one the plugin created:
same order number, amount and currency.

Signals can arrive in any order, together and more than once. The order is marked as paid once.

If the merchant edits an order between the creation of its payment and the payment, the order is marked as paid all
the same. The note says what was paid and what the total is, and the merchant gets the alert `payment-mismatch`.

A notification for a payment the shop does not know is answered with 200 and changes nothing. A webhook whose
signature check fails is answered with 401, ignored and logged.

### What each GoPay state does

| GoPay state | nopCommerce payment status | Order |
| --- | --- | --- |
| `CREATED` | Pending | Unpaid, nobody tried to pay |
| `PAYMENT_METHOD_CHOSEN` | Pending | Unpaid, waiting for the result (for example a bank transfer) |
| `PAID` | Paid | Marked as paid through nopCommerce's own order processing; its e-mails and events follow |
| `CANCELED`, `TIMEOUTED` | Pending | Stays unpaid and can be paid again. The plugin never cancels an order |
| `PARTIALLY_REFUNDED` | Partially refunded | See [Refunds](#refunds) |
| `REFUNDED` | Refunded | See [Refunds](#refunds) |
| `AUTHORIZED`, anything unknown | unchanged | Recorded in a note; nothing else happens |

### What the customer sees on return

| Situation | Page |
| --- | --- |
| `PAID` | nopCommerce's "order completed" page |
| `PAYMENT_METHOD_CHOSEN` | "We are waiting for your payment", no pay-again button |
| `CREATED` | "Payment was not completed", button "Continue to payment" |
| `CANCELED`, GoPay reports no failed attempt | "Payment cancelled", button "Pay again" |
| `CANCELED`, GoPay reports a failed attempt | "Payment failed", button "Pay again" |
| `TIMEOUTED` | "Payment failed: the time to pay ran out", button "Pay again" |
| GoPay could not be asked, or another state | "We are verifying your payment" |
| The order was cancelled in the meantime | "The order was cancelled" |
| The order was cancelled and GoPay reports the payment as paid | "The order was cancelled, but your payment arrived" |
| The visitor is not the order's customer (another browser, another store) | "Thank you", with nothing about the order |
| A payment the shop does not know | Redirect to the home page |

The customer never sees GoPay's codes or error texts. Those go to the merchant.

### Paying again

- The result pages offer it while the order can be paid.
- The customer's order page offers nopCommerce's "Retry payment" button only when nopCommerce's setting
  `AllowRePostingPayments` is on.
- Not offered while a payment of the order waits for its result (`PAYMENT_METHOD_CHOSEN`), or while a payment was
  paid and has not reached the order yet. This prevents paying twice. A payment older than 8 days no longer counts as
  waiting: GoPay waits 7 days at most.
- Not offered to a customer, or in a store, the plugin is limited not to serve.
- An order that is paid, cancelled or deleted cannot be paid.
- The customer continues with the previous payment when nobody tried to pay it, it is younger than 55 minutes and it
  still matches the order's amount and currency. Otherwise a new payment is created. GoPay expires an untouched
  payment after one hour by default.
- In the fallback currency a new payment is converted with the exchange rate of that moment, so its amount can
  differ from the first one.

### Cancelled orders and nopCommerce's auto-cancel

- When an order is cancelled or deleted in nopCommerce, the plugin cancels its GoPay payment at GoPay if nobody has
  tried to pay it yet. GoPay allows that only in the state `CREATED`. A payment already under way cannot be stopped.
- If money arrives for a cancelled order, the order is not changed. It gets a note and the merchant gets the alert
  `paid-order-cancelled`: refund the payment or restore the order.
- nopCommerce saves an order as a whole. Its auto-cancel can write over an order that was marked as paid a moment
  before; the order is then cancelled and unpaid. It gets a note and the merchant gets the alert `paid-order-cancelled`.
- If a second payment of one order ends up paid, the order is not changed. It gets a note and the merchant gets the
  alert `second-payment`. The plugin does not refund on its own.
- nopCommerce 5.00 can cancel unpaid orders by itself (order settings). The plugin does not change those settings.
  GoPay waits up to 7 days for a bank transfer, and an untouched payment can be paid for an hour. A shorter
  auto-cancel delay cancels orders whose payment is still on its way. The checklist warns about it.

### What the merchant sees on the order

- Order notes, hidden from the customer: payment created (with GoPay's payment ID; in the fallback currency also
  currency, amount and rate), state changes, refunds, anything the plugin refused to act on and why. Each note
  carries GoPay's own values next to the plain sentence.
- GoPay's payment ID of the payment that paid the order is in the order's capture transaction ID.
- The "GoPay payments" block lists the order's payments: ID, date, amount, state, refunds, the data GoPay returned,
  and the button "Check status with GoPay now". The button needs the permission to manage payment methods. Admins
  who only manage orders see the block without the button. Vendors do not see the block.

### Switching environment or credentials

Every payment remembers the environment and the GoID it was created with. Status checks, cancellation and refunds
of that payment go there, also after a switch. If those credentials are no longer stored in the plugin, the action
ends with a message and the order is not changed.

## Refunds

Use nopCommerce's "Refund" and "Partial refund" buttons on the order page. Several partial refunds are possible
until their sum reaches the paid amount. The offline buttons do not contact GoPay.

**GoPay never completes a refund at once.** It accepts the request and settles it later. nopCommerce's refund
buttons expect an immediate result, so for a GoPay order the plugin answers them itself:

- After an accepted request the order page shows a green message: "Refund of … requested at GoPay (refund ID …).
  The order is updated when GoPay confirms the refund." The "Partial refund" window closes as for any successful
  refund, and the message appears on the order page. The order gets a note with GoPay's refund ID.
- The order is not changed yet: no new payment status, no "Order refunded" e-mails, no refund event of nopCommerce.
- When GoPay confirms the refund, the plugin records it on the order with nopCommerce's offline refund, and the
  order becomes "Refunded" or "Partially refunded". The confirmation comes through the event log, a webhook, opening
  the order, or "Check status with GoPay now".
- If GoPay reports that the refund failed, the order stays as it was, gets a note, and the merchant gets the alert
  `refund-failed`. The refund can be requested again.
- A request that was not sent, that GoPay refused, or of which it is not known whether GoPay took it, is an error:
  admin shows the reason in red, the order gets nopCommerce's note "Unable to refund order. Error 0: …" (or "Unable to
  partially refund order."), and the system log an entry at level Error that starts with `[GoPay] Unable to`.

How it works: the plugin puts itself in front of nopCommerce's order processing service (`IOrderProcessingService`).
"Refund" and "Partial refund" of a GoPay order go to the plugin, after nopCommerce's own checks; every other call,
and every call for another payment method, goes to the service that was registered before, unchanged. This has
consequences for other plugins and code:

- A plugin that registers its own `IOrderProcessingService` before this plugin (its `INopStartup.Order` is lower than
  3000) keeps working: the plugin passes everything else to it.
- A plugin that registers its own `IOrderProcessingService` after this plugin (`Order` higher than 3000) replaces
  it. Refunds still work and the order is still changed only when GoPay confirms the refund, but an accepted request
  is shown as a red error again, with nopCommerce's note "Unable to refund order. Error 0: Refund of … requested at
  GoPay …" and an Error entry of nopCommerce in the system log. The same happens with equal `Order` values, in an
  order that is not defined.
- Code that calls `RefundAsync` or `PartiallyRefundAsync` of `IOrderProcessingService` for a GoPay order gets no
  errors when GoPay accepted the request. That does not mean that the order was refunded: read the order again
  later. Code that calls the payment method's `RefundAsync` directly always gets an error, also for an accepted
  request, so that it does not change the order.

Other rules:

- A refund goes out in the currency the payment was charged in. For a payment in the fallback currency the amount
  entered in admin is converted with the rate recorded for the payment, and the message shows both amounts.
- A refund issued directly in the GoPay account is recorded on the order the same way.
- A refund is never recorded twice. Refunds are told apart by GoPay's refund ID.
- When GoPay refuses a request, admin shows the reason in plain words followed by GoPay's answer. A card payment can
  at first be refunded only in full, and in part only once the card company has processed it.
- If GoPay does not answer a refund request, answers with an error on its side, or its answer cannot be read, it is
  not known whether GoPay took it. Check the payment in the GoPay account before repeating it. A refund GoPay did take
  is recorded on the order once it is settled.
- One refund of an order is requested at a time. A second click while GoPay is being asked sends nothing.
- What was refunded with the offline buttons has not left GoPay. After that a refund sends GoPay the amount asked for,
  not all that is left of the payment. The same goes for an order whose total was changed after the payment.
- Refunds go back to the method the customer paid with.

## Alerts

The plugin alerts the merchant when a person has to act.

### System log (always)

Every alert is one entry in nopCommerce's system log (System → Log) in this form:

```
[GoPay] Alert [<code>]: <sentence> Store: <name> (ID <id>) Order: <order number> (ID <id>) GoPay payment: <id> GoPay: <GoPay's own values>
```

A part that does not apply is `-`.

| Code | Level | Raised when |
| --- | --- | --- |
| `credentials-rejected` | Error | GoPay rejects the credentials. The payment option leaves checkout until GoPay accepts them. Not raised for newly entered credentials, which are refused on the configuration page |
| `payment-create-failing` | Error | A payment could not be created for the third time within 10 minutes |
| `currency-refused` | Error | GoPay refuses a payment because of its currency |
| `payment-mismatch` | Error | The payment GoPay reports does not match its order; the order is not changed. Or the amount paid differs from the total of the order, which was changed after the payment was created; the order is marked as paid |
| `paid-order-cancelled` | Error | Money was received for an order that is cancelled or cannot be marked as paid |
| `second-payment` | Error | A second payment was received for an order that is already paid |
| `refund-failed` | Error | A requested refund failed at GoPay |
| `event-log-unreadable` | Warning | The event log could not be read for 60 minutes |

Every log entry the plugin writes starts with `[GoPay]`; an alert starts with `[GoPay] Alert`. These prefixes, the
codes, the levels and the order of the parts are documented behaviour. Tools that forward the system log can rely on
them. They change only with a changelog entry.

Entries that start with `[GoPay]` but not with `[GoPay] Alert` are not alerts. This includes a repeated occurrence of
a cause the merchant was already alerted about, written at the level of the alert. A tool that should forward alerts
only matches `[GoPay] Alert`.

### E-mail and SMS

- E-mail: on by default. Sent to the alert e-mail address, or to the address of the store's default e-mail account
  when the field is empty. The text is the message template `GoPay.Alert`.
- SMS: off by default. Sent through the SMS provider active in the shop. With no active provider nothing is sent and
  nothing fails. The text carries the alert code, the store and the order number.
- The same alert is not sent again within 24 hours. `credentials-rejected` is sent once per rejection.
- A channel that fails does not affect the payment or the other channels.

## The schedule task

Installing adds the schedule task "Read event log (GoPay plugin)" (System → Schedule tasks), every 300 seconds by
default. It reads GoPay's event log of each account in use (the GoID of the environment each store uses) and of each
account with an open payment or refund, processes events it has not seen, and prunes the record of exchanges. An
account whose credentials GoPay rejected is left out until GoPay accepts them.

Without it a payment whose notification did not arrive stays unconfirmed until the customer or an admin opens the
order, and refunds are confirmed only that way or by a webhook.

Things to know, all of them nopCommerce's own behaviour:

- nopCommerce starts schedule tasks with an HTTP request to the URL of the first store. If the server cannot reach
  that URL, no task runs.
- After changing the task's period, restart the application. The plugin cannot detect a missing restart.
- nopCommerce records a successful run only when the task does not fail. The task fails on purpose when the event
  log of any account could not be read, so that admin shows it.

GoPay keeps events for 30 days. Events older than that are gone.

## Several stores

- Every setting can be set for all stores or overridden per store with nopCommerce's store selector on the
  configuration page. Each store can have its own GoPay account, environment, currencies and alerts.
- A payment remembers its store, environment and GoID. Return and notification addresses use the URL of the store
  the order was placed in. Status checks, refunds and alerts use the settings of the order's store. An alert about an
  account uses the settings of the only store with that account; with several stores, the settings of all stores.
- A signal is matched to its order by the payment ID, not by the address it arrived at. Stores that share one GoID
  work the same way, and their event log is read once.
- A customer of one store cannot open the plugin's result pages of, or pay, an order of another store.
  nopCommerce's own order details page shows a customer's order on every store's domain; the "Retry payment"
  button is offered only in the order's store.
- Order notes, alerts and the message shown after a refund request are in the default language of the order's
  store, whatever language the admin uses.

Limits:

- Stores that share a GoID must use the same Client ID and Client Secret. GoPay's verdict on credentials is kept
  per environment and GoID, so wrong credentials saved for one store remove the payment option from every store
  with that GoID until correct ones are saved. The checklist warns about stores whose credentials differ.
- Saving a quick setup step with a store selected turns every value of that step into an override for that store,
  including values left unchanged.
- nopCommerce shows the "GoPay payments" block on the admin order page according to the store the admin is opened
  on, not the order's store. If the plugin is limited to stores, open admin on one of them. If it is limited to
  customer roles, only admins with one of these roles see the block.
- Not verified: notifications and webhooks with several stores, and stores on HTTPS domains. The check ran with two
  stores on local addresses that GoPay cannot reach.

## Data sent to GoPay

When a payment is created, the plugin sends GoPay the following. Customer data comes from the order's billing
address.

| Data | Source | Why |
| --- | --- | --- |
| E-mail | billing address | GoPay requires it |
| First name, last name | billing address | optional at GoPay; sent when filled in |
| Phone | billing address | optional at GoPay; sent only in international format (`+…` or `00…`), otherwise left out |
| Street | billing address, first address line | optional at GoPay; sent when filled in |
| City, postal code | billing address | optional at GoPay; sent when filled in |
| Country | billing address, three-letter ISO code | optional at GoPay; sent when filled in |
| Amount and currency | the order | the charge |
| Order number | the order's number as the customer sees it | identifies the payment in the GoPay account |
| Order description | text "Payment for order number: N" | shown with the payment in the GoPay account |
| Return and notification address | the order's store URL | where GoPay sends the customer and the notification |

Nothing else about the customer or the order is sent: no order lines, no shipping address, no second address line,
no company.

A refund request carries the GoPay payment ID and the amount.

Also relevant for a privacy notice:

- The customer pays on GoPay's gateway, so the customer's browser talks to GoPay directly.
- The plugin stores GoPay's answer about each payment in its own table, without the per-payment secret.
- With the debug log on, the content of the exchanges is recorded with secrets removed and e-mail, phone, name and
  address masked. It is kept for 7 days.
- Client Secrets are stored in nopCommerce's settings. Access tokens are kept in memory only.

## Known limits

From GoPay's API v4:

- The shop cannot preselect or limit the payment methods on the gateway, and cannot choose its language.
- No order lines are sent to GoPay.
- Events are available for 30 days.

Not part of the plugin:

- Paying on the shop's own page (GoPay's card form, Apple Pay, Google Pay or QR payment embedded in the shop).
- Saved cards, recurring payments, payment links. The option is not offered for a cart with a recurring product.
- Pre-authorisation. Capture and void are not supported.
- Cancelling unpaid orders. That is nopCommerce's auto-cancel.
- GoPay's certification for plugins.

Behaviour to be aware of:

- A plugin that replaces nopCommerce's order processing service after this one brings back the red message for an
  accepted refund, see [Refunds](#refunds).
- In GoPay's sandbox a partial refund of a fresh card payment was refused with status 409, and GoPay also created a
  refund in state `FAILED`. The merchant then gets the refusal at once and a `refund-failed` alert a moment later.
- The button "Check status with GoPay now" needs the permission to manage payment methods. Order staff without it
  see the block but not the button.
- The lists of plugins and payment methods in admin always show the GoPay symbol, whatever logo is set for checkout.
- The order number sent to GoPay is cut to 128 characters, the description to 256.
- A stored event whose payment can never be checked (GoPay does not know the payment, or its credentials are no
  longer stored) is given up 24 hours after it was received, with one log entry.
- Uninstalling keeps the plugin's tables, see [Uninstalling](#uninstalling).

Not verified yet:

- Webhooks sent by GoPay. The receiver and the signature check are covered by automated tests with generated keys.
- SMS alerts with a configured SMS provider.
- A paid payment and a refund on SQL Server and MySQL.
- A payment that expired at GoPay, in a running shop. Automated tests cover it.
- The `DROP TABLE` statements for SQL Server and MySQL.

## Troubleshooting

Start with the checklist on the configuration page. Then "GoPay technical details" and the system log (entries
start with `[GoPay]`, alerts with `[GoPay] Alert`).

| Symptom | Look at |
| --- | --- |
| The payment option is not in checkout | Checklist: credentials missing or not accepted, no accepted currency, the customer's currency not accepted, option not active, limits to stores, roles or countries. Carts with a recurring product never get it. With the debug log on, a customer turned away because of the currency is written to the system log |
| "GoPay rejected the credentials" on save | The GoID, Client ID and Client Secret of that environment. Test and production values are different. GoPay's answer is shown next to the message |
| Customer paid, order is still unpaid | Order notes and the "GoPay payments" block; click "Check status with GoPay now". Then the checklist: last notification, schedule task |
| Orders are confirmed only after the customer returns | GoPay cannot reach the store URL, or the schedule task does not run |
| The checklist says no notification has ever arrived | The store URL must be public HTTPS. Check Configuration → Stores |
| The schedule task shows no successful run | System → Schedule tasks and the system log. The server must reach the first store's URL. After changing the period, restart the application |
| Customer returned and saw "We are verifying your payment" | GoPay could not be asked at that moment, or the payment did not match the order. The order is updated by the next signal. See the system log |
| No "Retry payment" button on the customer's order page | nopCommerce's setting `AllowRePostingPayments`. A payment waiting for its result also hides it |
| Refund shows a red message "Refund of … requested at GoPay" | The refund was requested. Another plugin replaced nopCommerce's order processing service after this one, see [Refunds](#refunds) |
| Partial refund refused | A card payment can at first be refunded only in full. Refund in full or try later |
| No alert e-mail | Checklist: alert channels. The message template `GoPay.Alert` must exist and be active, and there must be an address |
| No "order paid" e-mail to the customer | nopCommerce's templates `OrderPaid.CustomerNotification` and `OrderPaid.StoreOwnerNotification` are inactive in a new nopCommerce installation. Activate them in the message templates. The same goes for `OrderRefunded.CustomerNotification` |
| Webhook refused | "GoPay technical details" shows the last refused webhook and why. The credentials need the permission `shared:read` |
| An order was cancelled before its bank transfer arrived | nopCommerce's auto-cancel delay, see [Cancelled orders](#cancelled-orders-and-nopcommerces-auto-cancel) |

For a bug report, attach the text from "Copy everything as text" on "GoPay technical details". It contains no
secrets.

## Build and test

The plugin is built against nopCommerce's source. Use nopCommerce `release-5.00.1` and the .NET 10 SDK its
`global.json` asks for.

### Build

See [From source](#from-source). Compiler warnings are errors.

### Package

```sh
build/package.sh <nopCommerce src folder> [output folder]
```

Builds the plugin in Release and writes `Payments.GoPay-<version>.zip`, by default into `dist/`. The version is the
one in `plugin.json`. With `--no-build` as the first argument it packages what is already built in
`<src>/Presentation/Nop.Web/Plugins/Payments.GoPay`. Needs `zip`.

### Tests

`Nop.Plugin.Payments.GoPay.Tests` uses nopCommerce's own test base (`Nop.Tests`), which locates `Nop.Web` relative
to the test project. The test project therefore has to lie two folders below nopCommerce's `src`, for example
`src/Tests/Nop.Plugin.Payments.GoPay.Tests`. It looks for the plugin project next to itself, then in
`src/Plugins/Nop.Plugin.Payments.GoPay`; `-p:GoPayPluginProject=<path to the .csproj>` overrides that.

```sh
dotnet test src/Tests/Nop.Plugin.Payments.GoPay.Tests/Nop.Plugin.Payments.GoPay.Tests.csproj \
    --filter "TestCategory!=Sandbox"
```

The script the GitHub workflows use does all of it in one step. It copies both projects into a nopCommerce checkout
(replacing `src/Plugins/Nop.Plugin.Payments.GoPay` and `src/Tests/Nop.Plugin.Payments.GoPay.Tests` there), runs
the tests without the `Sandbox` category and builds the zip:

```sh
build/ci.sh <nopCommerce checkout> [output folder]
```

Tests of the category `Sandbox` call GoPay's sandbox. They run only when asked for and need these environment
variables:

```sh
export GOPAY_TEST_GOID=...
export GOPAY_TEST_CLIENT_ID=...
export GOPAY_TEST_CLIENT_SECRET=...
dotnet test src/Tests/Nop.Plugin.Payments.GoPay.Tests/Nop.Plugin.Payments.GoPay.Tests.csproj \
    --filter "TestCategory=Sandbox"
```

### Workflows and releases

| Workflow | Runs on | Does |
| --- | --- | --- |
| `.github/workflows/build.yml` | push to `main`, pull request | builds against nopCommerce `release-5.00.1`, runs the tests, builds the zip |
| `.github/workflows/release.yml` | tag `v<version>` | the same, then attaches the zip to the GitHub release of the tag |

The tag and `plugin.json` must carry the same version. Nobody builds a release by hand.

### Layout of the code

| Folder | Contents |
| --- | --- |
| `Services/Api/` | The GoPay client. Knows GoPay only. A change of GoPay's documentation is handled here |
| `Services/` | Order sync: payments, the status check, refunds, events, alerts, currencies, checklist |
| root, `Controllers/`, `Components/`, `Factories/`, `Models/`, `Views/` | The payment method, admin pages, customer pages, notification and webhook endpoints |
| `Data/`, `Domain/` | Tables and migrations |
| `Localization/` | `en.json` and `cs.json` |

Tunable numbers (periods, time limits, retention) are constants in `GoPayDefaults.cs`.
