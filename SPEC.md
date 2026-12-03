# GoPay payment plugin for nopCommerce — specification

Describes version 1.0.

Built on GoPay Payments API v4, as documented at api-docs.gopay.com (documentation release 5.2.0 of 27 October 2026).

Requirement levels: **Must** = version 1.0 is not done without it. **Should** = wanted in version 1.0, not essential.
What is deliberately left out is in section 10.

Requirements carry an ID (CHK-1, PAY-3…) so that the code and the tests can point at them.

---

## 1. Purpose

A free, open-source nopCommerce plugin that lets a shop take payments through the GoPay payment gateway.

- It works on a plain nopCommerce installation, in multi-step and one-page checkout, and with the default theme.
- Quality goal: it should read and behave like a plugin written by the nopCommerce team.
- It is built on GoPay's newest API, v4. What v4 does not offer yet is listed in section 10.
- GoPay's certification for plugins ("Certified GoPay supplier") is optional. Version 1.0 does not aim for it.
- Published under the MIT licence as `Nop.Plugin.Payments.GoPay` (system name `Payments.GoPay`), author "SUMA".

## 2. Terms

- **Merchant** — the shop owner or admin user configuring the plugin.
- **Customer** — the person paying.
- **Gateway** — GoPay's hosted payment page. It offers every payment method enabled on the merchant's GoPay account;
  the customer chooses there.
- **Payment** — one GoPay payment, identified by GoPay's payment ID. One order can have several payments over time
  (a failed attempt, then a successful one).
- **Return** — the customer's browser coming back from the gateway to the shop.
- **Notification** — a plain call from GoPay's server to the shop, made whenever a payment changes state. It carries
  only the payment ID (NOT-2).
- **Webhook** — GoPay's server sending a signed event ("payment paid", "refund failed"…) to one address per GoID.
  GoPay sets that address up on the merchant's request; it cannot be set through the API.
- **Event log** — GoPay's list of everything that happened on the merchant's GoID in the last 30 days, which the
  plugin can read.
- **Status check** — the plugin asking GoPay for the current state of a payment or refund. It is the only trusted
  source; return, notification, webhook and event log only say that something changed.
- **GoID** — GoPay's identifier of one e-shop within the merchant's GoPay account.
- **GoPay payment states**, in GoPay's own words: `CREATED` (no attempt to pay yet), `PAYMENT_METHOD_CHOSEN` (an
  attempt is under way and its result is not known, e.g. a bank transfer), `PAID`, `CANCELED` (the customer gave up,
  the payment was declined, or the merchant cancelled it), `TIMEOUTED` (expired), `PARTIALLY_REFUNDED`, `REFUNDED`.

## 3. The main flows

### 3.1 Customer pays successfully

1. In checkout the customer picks the payment option.
2. The customer confirms the order. nopCommerce creates the order as unpaid and sends its usual "order placed" e-mails.
3. The plugin creates a GoPay payment for the order and sends the customer to the gateway.
4. The customer chooses a method there (card, bank transfer, Apple Pay, Google Pay…) and pays.
5. GoPay tells the shop that the payment changed; the plugin checks the payment with GoPay and marks the order paid.
   nopCommerce sends its usual "order paid" e-mails.
6. The customer returns to the shop and sees "order completed".

Steps 5 and 6 can happen in either order or at the same moment. Step 6 may never happen. The result must be the same.

### 3.2 Customer does not finish

The customer returns without paying, the payment is declined, or it expires. The order stays unpaid. The customer sees
what happened and can pay again, now or later from the order page.

### 3.3 Payment takes days

The customer chooses an ordinary bank transfer. The order waits, the customer sees "we are waiting for your payment",
and the order is marked paid when GoPay confirms the money, which can be up to 7 days later.

### 3.4 Merchant refunds

The merchant refunds an order, fully or partly, from the nopCommerce order page. GoPay accepts the request and
confirms it a little later; the money goes back to the method the customer used.

---

## 4. Checkout and payment

### 4.1 Offering the payment option

- **CHK-1 (Must)** The plugin appears in nopCommerce checkout as one payment option, in multi-step and in one-page
  checkout, with a name and a description. Both are the merchant's to write, per language. A shop whose customers do
  not know GoPay can call the option "Pay by card".
- **CHK-2 (Must)** No text a customer sees assumes they know GoPay. The default description of the option and the
  default texts of the result pages (section 4.4) describe the payment in general words. The default name of the
  option is "GoPay". The merchant can change every one of them.
- **CHK-3 (Should)** The logo shown next to the option is the merchant's choice: GoPay's logo, a neutral "card
  payment" logo shipped with the plugin, or none.
- **CHK-4 (Must)** The option is offered only when the plugin can actually take the payment: it is configured, the
  active credentials were accepted by GoPay, and there is a currency to charge (CUR-2, CUR-3). Otherwise it is not
  shown; the customer never meets a dead end. The same is looked at when the order is confirmed (the customer can have
  changed the currency since): an order that could not be paid is not placed.
- **CHK-5 (Must)** The option is not offered for carts with recurring products.
- **CHK-6 (Must)** nopCommerce's own controls keep working without plugin code: activate/deactivate, limit to stores,
  limit to customer roles, restrict by country, display order.
- **CHK-7 (Must)** The customer chooses the payment method on the gateway, not in the shop. The payment-information
  step of checkout is skipped where nopCommerce allows it.
- **CHK-8 (Must)** Which methods the gateway offers is decided in the merchant's GoPay account, not in the plugin. To
  stop offering a method, the merchant switches it off at GoPay. The plugin has no setting for it, because API v4
  gives the shop no say in it. The same goes for the gateway's language. The setup instructions say so (section 6.5).
- **CHK-9 (Must) Apple Pay and Google Pay** are available to the customer on the gateway. Google Pay works there
  without any action by the merchant. Apple Pay has to be active in the merchant's GoPay account (Settings → Payment
  methods). In the test environment Apple Pay works only on an Apple device signed in with an Apple sandbox tester
  account, so it is tested on a real device before release.
- **CHK-10 (Must)** If the merchant has set an additional fee (section 6.3), nopCommerce shows it next to the payment
  option and in the order totals, the way it does for any payment method, and it is part of the amount charged
  through GoPay. With the default of zero nothing is shown or charged.
- **CHK-11 (Should) Payment method logos.** Under the description of the option, in both checkout modes and visible
  without selecting it, a row of logos of the methods the merchant ticked: Visa, Mastercard, Maestro, Apple Pay,
  Google Pay, bank transfer. Default for a new and an updated shop: Visa and Mastercard, which every GoPay account
  takes; the wallets and bank transfers depend on the merchant's GoPay account (CHK-8, CHK-9). nopCommerce's list of
  options has no place for it: the row is rendered in the widget zone below the list and a script moves it into the
  option, found by its system name. A theme without that markup shows no row. The logo files are shipped with the
  plugin; their source and license are in `Content/payment-logos/NOTICE.txt`.

### 4.2 Currency

- **CUR-1 (Must)** Setting "Accepted currencies": any of GoPay's seven (CZK, EUR, PLN, USD, GBP, HUF, RON). The
  plugin never charges in a currency that is not ticked. Nothing is ticked after installation.
- **CUR-2 (Must)** A customer shopping in an accepted currency is charged in it, the exact amount shown in checkout.
- **CUR-3 (Must)** Setting "When the customer shops in a currency that is not accepted", with two choices:
  - **Do not offer this payment option** (default). That customer does not see it.
  - **Charge the fallback currency.** The merchant picks the fallback currency from the accepted ones. The customer
    is charged in it, converted with the shop's own exchange rate, and is told the currency and the amount before
    confirming the order. The order note records the currency, the amount and the rate.
- **CUR-4 (Must)** The configuration page explains both choices next to the setting, with an example.
- **CUR-5 (Must)** GoPay's API cannot tell the plugin which currencies the merchant's contract covers, and the
  configuration page says so. If GoPay refuses a payment because of its currency, the merchant is alerted with the
  currency named (section 7.2).

Example: a shop sells in CZK and EUR, its GoPay contract covers EUR only, so the merchant ticks EUR. With "do not
offer this payment option", CZK customers do not see it at all. With EUR as the fallback currency, they pay the EUR
equivalent.

### 4.3 Creating the payment and going to the gateway

- **PAY-1 (Must)** After the order is placed the plugin creates a GoPay payment for exactly the amount and currency
  given by CUR-2 or CUR-3 and sends the customer to the gateway by an ordinary redirect. The amount comes from the
  order as stored in the shop, never from anything the browser sends.
- **PAY-2 (Must)** GoPay receives, from the order's billing address: e-mail (GoPay requires it), first and last name,
  phone, street, city, postal code and country. The phone is sent only in international format. Nothing else about
  the customer is sent.
- **PAY-3 (Must)** GoPay receives the shop's order number (the one the merchant and customer see) and a description
  "Payment for order number: N", editable per language. These are what the merchant sees in the GoPay account.
- **PAY-4 (Must)** Return and notification addresses point to the store the order was placed in, on that store's own
  domain, over HTTPS. GoPay refuses a return address that is not HTTPS in production.
- **PAY-5 (Must)** If the payment cannot be created (GoPay unreachable, credentials rejected, GoPay refuses the
  request), the order stays unpaid, the customer sees the "payment failed" page with a way to try again, and the
  merchant is informed (section 7).

### 4.4 Coming back from the gateway

On every return the plugin asks GoPay for the state of that payment and shows one of these pages. Each has the order
number, a link to the order and a continue button, and uses the theme's standard look.

| GoPay state | Customer sees | Order |
| --- | --- | --- |
| `PAID` | nopCommerce's "order completed" page | Marked paid |
| `PAYMENT_METHOD_CHOSEN` | "We are waiting for your payment" with a plain explanation that the order is paid once the bank confirms; no pay-again button | Stays unpaid, waiting |
| `CREATED` (customer left the gateway without trying) | "Payment was not completed" with a button to continue paying | Stays unpaid |
| `CANCELED`, GoPay reports no failed attempt | "Payment cancelled" with a button to pay again | Stays unpaid |
| `CANCELED`, GoPay reports a failed attempt | "Payment failed" with a button to pay again | Stays unpaid |
| `TIMEOUTED` | "Payment failed": the time to pay ran out; a button to pay again | Stays unpaid |
| anything else | "We are verifying your payment" (RET-3) | Unchanged |

- **RET-1 (Must)** The return is never trusted on its own. It only triggers the status check.
- **RET-2 (Must)** A return for a payment the shop does not know sends the visitor to the home page. A return for a
  known payment by a visitor who is not the order's customer still triggers the status check, but shows a neutral
  "thank you, we will confirm your order by e-mail" page with nothing about the order. This is the normal case when
  a guest pays in a banking app and comes back in a different browser.
- **RET-3 (Must)** If GoPay cannot be reached during the return, or reports a state the plugin does not expect, the
  customer sees a neutral "we are verifying your payment" page; the order is updated when GoPay's next signal
  arrives (section 5.1).
- **RET-4 (Must)** The customer reads plain words in their language and never sees GoPay's codes or GoPay's own
  error sentences. Those go to the merchant (ORD-5).
- **RET-5 (Must)** A return for an order that has been cancelled in the meantime (for example by nopCommerce's
  auto-cancel) says that the order was cancelled and offers no pay-again button. If GoPay reports the payment as
  paid, the page says the shop will get in touch, and EDG-1 applies.

### 4.5 Paying again

- **PAY-6 (Must)** The customer can pay an unpaid order again from the result pages and from the order page ("Retry
  payment", under nopCommerce's own setting that allows it).
  - While a payment of the order is waiting for its result (`PAYMENT_METHOD_CHOSEN`), paying again is **not**
    offered, to prevent paying twice. Before a payment is created, GoPay is asked about the earlier ones that can still
    become paid. A payment older than GoPay's longest wait and a day does not count as waiting.
  - nopCommerce's limits of the plugin to stores and customer roles apply (CHK-6).
  - If the previous payment was created but never attempted, has not expired and still matches the order's amount
    and currency, the customer continues with the same payment. Otherwise a new payment is created. GoPay expires
    a payment nobody tried to pay after one hour by default.
  - An order that is paid, cancelled or deleted cannot be paid.
- **PAY-7 (Should)** When an order is cancelled in nopCommerce, by anyone or by auto-cancel, or deleted, the plugin
  cancels the order's GoPay payment at GoPay if nobody has tried to pay it yet, so that it cannot be paid afterwards.
  GoPay allows this only for a payment in `CREATED`; a payment already under way cannot be stopped (EDG-1).

---

## 5. Keeping the order in step with GoPay

### 5.1 How the plugin learns that something changed

Four signals, all leading to the same status check. The first three need no setting on GoPay's side.

- **NOT-1 (Must) Return.** Section 4.4.
- **NOT-2 (Must) Notification.** A server-to-server call, independent of the customer's browser:
  1. When the plugin creates a payment, it gives GoPay a notification address on the shop's own domain.
  2. Whenever that payment changes state (paid, cancelled, expired, refunded), GoPay's server makes a plain HTTP
     request to that address with the payment ID and nothing else: no state, no amount, no signature.
  3. The plugin takes the ID, asks GoPay for the payment's current state (status check) and updates the order.

  This is what marks an order paid when the customer pays and then closes the browser without returning to the shop.
  Because the call itself proves nothing, anyone could send one; that is harmless, since only GoPay's answer to the
  status check changes anything.
- **NOT-3 (Must) Event log.** The plugin regularly reads GoPay's event log of each account in use, and of each account
  with an open payment or refund, and acts on every event it has not seen: payment paid, cancelled or expired, refund
  settled or failed. An account whose credentials GoPay rejected is left out until GoPay accepts them. This is how
  nothing is missed when a notification did not arrive, and how a failed refund is noticed at all. It runs as a
  nopCommerce scheduled task, which the merchant can retime or switch off. Events older than 30 days are gone at
  GoPay.
- **NOT-4 (Should) Webhooks.** The plugin accepts GoPay's signed webhooks and checks the signature before acting on
  them; one that fails the check is ignored and logged. The plugin shows the address and the event types the
  merchant has to send to GoPay to have webhooks switched on (GoPay sets them up by e-mail request). The plugin
  works fully without them; they make the reaction faster and are GoPay's recommended way.

Rules for all of them:

- **NOT-5 (Must)** No signal is lost: GoPay is told "received" only when the shop has dealt with the signal or has
  stored it safely to deal with. Otherwise GoPay is told to try again. GoPay waits at most 25 seconds for the answer
  to a webhook and retries a failed one 20 times over nine hours.
- **NOT-6 (Must)** A signal about a payment or refund the shop does not know changes nothing.
- **NOT-7 (Must)** Signals arrive in any order and more than once. Repeats and late arrivals change nothing that is
  already up to date. An event type the plugin does not know is ignored, not treated as an error.

### 5.2 One order update, however many signals

- **ORD-1 (Must)** The signals of section 5.1 can arrive in any order or together. The order is marked paid exactly
  once: one "paid" note, one set of "order paid" e-mails, one stock and reward-points effect.
- **ORD-2 (Must)** Before any change the plugin checks that the payment GoPay reports is the one it created for this
  order: same order, same amount, same currency. On a mismatch nothing changes, and the merchant is alerted. When the
  order was changed after its payment was created, so that the amount is no longer its total, the order is marked as
  paid and the merchant is alerted.
- **ORD-3 (Must)** All changes go through nopCommerce's normal order operations, so order status, e-mails, events and
  other plugins react as for any other payment method.

### 5.3 What each GoPay state does to the order

| GoPay state | nopCommerce payment status | Notes |
| --- | --- | --- |
| `CREATED` | Pending | Customer has not tried to pay |
| `PAYMENT_METHOD_CHOSEN` | Pending | Recorded as "waiting for payment" so merchant and customer can see it |
| `PAID` | Paid | Order moves on by nopCommerce's own rules |
| `CANCELED`, `TIMEOUTED` | Pending | The order stays unpaid and payable again; the plugin does not cancel it (section 5.6). GoPay's reason, when given, is recorded on the order |
| `PARTIALLY_REFUNDED` | Partially refunded | Whoever started the refund: nopCommerce admin or the GoPay account |
| `REFUNDED` | Refunded | Same |
| `AUTHORIZED`, anything unknown | unchanged | Recorded and logged; never an error for the customer. `AUTHORIZED` belongs to pre-authorisation, which the plugin does not use. GoPay adds states over time |

### 5.4 What the merchant sees on the order

- **ORD-4 (Must)** Every payment event leaves a short note on the order, hidden from the customer: payment created
  (with GoPay's payment ID), state changes, refunds with GoPay's refund ID, anything the plugin refused to act on
  and why, and, when GoPay reports them, the method used and the reason of a failure. Notes carry no personal data
  beyond what the order already shows, no card numbers and never any credentials.
- **ORD-5 (Must) GoPay's own words next to ours.** Wherever the merchant is told about something GoPay reported — in
  order notes, admin messages, alerts and the log — the plain sentence is followed by exactly what GoPay sent: the
  state code (for example `CANCELED`), GoPay's reason for a failed payment, and for a refused request the HTTP
  status, error name, message and detail. API v4 has no numbered error codes; these values are all GoPay gives, and
  they are what GoPay's support asks for.
- **ORD-6 (Must)** GoPay's payment ID of the successful payment is stored in the order's standard transaction field,
  so the merchant can find the payment in the GoPay account.
- **ORD-7 (Should)** The admin order page shows a GoPay block: all payments made for the order with ID, date, amount,
  current state and refunds, a button "Check status with GoPay now", and, folded away, the data GoPay returned for
  each of them.
- **ORD-8 (Must)** Besides the event log (NOT-3), the state is checked once when the customer or the merchant opens
  an unpaid order. The plugin never asks GoPay about single payments in a loop.

### 5.5 Cases that need care

- **EDG-1 (Must) Payment arrives for an order the shop has cancelled** (by the merchant, the customer, or
  nopCommerce's auto-cancel). The order cannot become paid. The plugin records it on the order and alerts the
  merchant that money was received for a cancelled order and should be refunded or the order restored. PAY-7 makes
  this rarer but cannot rule it out. An order that was marked as paid and then written over by a cancellation that had
  read it before is such a case as well. A restored order can be marked as paid by another payment of it.
- **EDG-2 (Must) Two payments for one order both end up paid** (possible when an old bank transfer completes after a
  second attempt by card). The second is recorded and the merchant is alerted to refund it. The plugin does not
  refund on its own.
- **EDG-3 (Must) Orders waiting for a bank transfer and nopCommerce's auto-cancel.** GoPay waits for a bank transfer
  1 to 7 days, depending on the bank. An auto-cancel delay shorter than that cancels orders whose payment is still
  on its way. The checklist warns about it (CHL-3) and the setup instructions explain it. Case EDG-1 covers what
  happens when it is left that way.
- **EDG-4 (Must) A payment GoPay no longer knows or will not touch.** A status check, a cancellation or a refund that
  GoPay refuses ends with a clear message to the merchant, not an error page, and nothing changes on the order.
- **EDG-5 (Must) An amount GoPay or the chosen method does not accept.** Whatever GoPay answers is handled as PAY-5
  or as a failed payment.
- **EDG-6 (Must) The merchant switches environment or changes credentials while payments are open.** Every payment
  remembers the environment and the GoID it was created with. Its status checks, cancellation and refunds always go
  there, also after the switch. A test payment never marks anything paid through the production connection, or the
  other way round. If the credentials it needs are no longer stored, EDG-4 applies.

### 5.6 nopCommerce's auto-cancel of unpaid orders

nopCommerce 5.00 can cancel unpaid orders by itself (Order settings: on/off, delay, payment methods to skip, whether
to restore the cart). That is the only automatic cancellation; the merchant configures it there.

- **AC-1 (Must)** The plugin never cancels an order, and adds no cancellation setting.
- **AC-2 (Must)** The plugin does not change or override the auto-cancel settings, and does not put itself on the
  list of skipped payment methods. Whether these orders are auto-cancelled is the merchant's choice. The plugin only
  reads the settings, for the checklist (CHL-3).
- **AC-3 (Must)** An order cancelled by auto-cancel is a cancelled order like any other: it cannot be paid again
  (PAY-6), its open GoPay payment is cancelled where possible (PAY-7), a return to it shows RET-5, and money
  arriving for it is EDG-1.

---

## 6. The merchant's admin

Everything here is restricted to admins who may manage payment methods. There are three pages:

- the **configuration page**, for everyday use (sections 6.1 to 6.4);
- **Quick setup**, for the first configuration (section 6.5);
- **Technical details**, for whoever needs to see exactly what is going on (section 6.6).

### 6.1 Layout of the configuration page

The page shows what matters first and keeps the rest out of the way. From top to bottom:

| Part | Contains |
| --- | --- |
| **Status** | One large icon and sentence that sum up the state, the environment in use, the checklist (section 6.2). A merchant who opens the page and sees "Production" and the green summary knows that all is well |
| **Connection** | The test/production switch; GoID, Client ID and Client Secret, for test and for production |
| **Checkout** | Where to edit the option's name and description; the logo choice (CHK-3); the payment method logos (CHK-11) |
| **Currencies** | Accepted currencies, what happens with any other currency, the fallback currency (section 4.2) |
| **Alerts** | E-mail and SMS alerts (section 7.2) |
| **Advanced** | Folded away by default: additional fee, debug log, webhook address and event types, link to Technical details |

- **CFG-1 (Must)** The page follows this layout. A plugin that is not configured yet shows, above everything else, a
  prominent link to Quick setup. Once configured, the link is a plain "Repeat quick setup".
- **CFG-2 (Must)** While the test environment is active, the Status part says so in a way that cannot be overlooked.

### 6.2 Checklist

The checklist tells the merchant whether the plugin and the shop around it are set up so that payments work. Each
item is OK, a warning or a problem, with one sentence saying what is wrong and what to do, and a link to the place
where it is fixed.

- **CHL-1 (Must)** The checklist is evaluated when the configuration page opens and on a "Check again" button.
  Checks that need GoPay contact GoPay only then, never in the background.
- **CHL-2 (Must)** When every item is OK, the checklist says so in one line.
- **CHL-3 (Must)** It covers at least:
  - credentials for the active environment are filled in and GoPay accepts them;
  - GoPay has granted the permissions the plugin needs (payments, event log, webhook keys), with what does not
    work without each;
  - stores that share a GoID use the same Client ID and Client Secret;
  - the payment option is active in nopCommerce, and for whom it is limited (stores, customer roles, countries);
  - the test environment is active while the option is offered to ordinary customers;
  - at least one accepted currency is ticked; each accepted currency exists in the shop; shop currencies that are
    not accepted, and what their customers get (CUR-3); the fallback currency has an exchange rate;
  - the shop's address is HTTPS;
  - the event-log task is switched on and its last run succeeded, with the time;
  - when the last notification and the last webhook arrived;
  - nopCommerce's auto-cancel is on with a delay shorter than GoPay's wait for bank transfers (EDG-3), or shorter
    than the one hour GoPay keeps an untouched payment open;
  - nopCommerce's setting that lets customers pay an order again is off (PAY-6);
  - SMS alerts are on but the shop has no active SMS provider; e-mail alerts are on but have no address;
  - alerts raised in the last seven days (section 7.2).
- **CHL-4 (Must)** The checklist is the home of every known way to misconfigure the plugin or the shop around it.
  A pitfall found later is added here, not only to the README.

### 6.3 Settings

| Setting | Part | Level | Notes |
| --- | --- | --- | --- |
| Environment: test / production | Connection | Must | Default test |
| GoID, Client ID, Client Secret — test | Connection | Must | Labelled exactly "GoID", "Client ID", "Client Secret", the names GoPay uses |
| GoID, Client ID, Client Secret — production | Connection | Must | Kept separately from the test set, so switching environments needs no retyping |
| Logo: GoPay / neutral / none | Checkout | Should | CHK-3 |
| Payment method logos: Visa, Mastercard, Maestro, Apple Pay, Google Pay, bank transfer | Checkout | Should | CHK-11. Default: Visa and Mastercard |
| Accepted currencies | Currencies | Must | CUR-1. Default: none |
| When the customer's currency is not accepted: do not offer / charge the fallback currency | Currencies | Must | CUR-3, explained on the page (CUR-4). Default: do not offer |
| Fallback currency | Currencies | Must | CUR-3. One of the accepted currencies. Used only with "charge the fallback currency" |
| Alert e-mails on / off, and the address | Alerts | Should | ALR-2. Default: on, to the store's default e-mail account |
| Alert SMS on / off, and the phone number | Alerts | Should | ALR-3. Default: off. Works only when the shop has an active SMS provider |
| Additional fee, as a fixed amount or a percentage of the order total | Advanced | Must | CHK-10. Default: zero. Shown with the info box from CFG-7 |
| Debug log on / off | Advanced | Must | LOG-3. Default off |

The option's name and description, the order description sent to GoPay and the texts of the result pages are
ordinary nopCommerce language resources, editable per language.

### 6.4 Behaviour of the configuration page

- **CFG-3 (Must)** Saving credentials checks them with GoPay straight away, for the environment they belong to, and
  tells the merchant plainly: accepted, or rejected and why (wrong Client ID or Client Secret, GoID not usable with
  them, GoPay unreachable), with GoPay's own answer next to it (ORD-5).
- **CFG-4 (Must)** The Client Secret is never shown again after saving and never sent back to the browser. Leaving
  the field empty keeps the stored value.
- **CFG-5 (Must)** Credentials rejected by GoPay during normal operation (changed or revoked) take the option out of
  checkout (CHK-4) and alert the merchant, instead of failing for each customer.
- **CFG-6 (Must)** The page tells the merchant how to keep real customers away from the test gateway: activate the
  option only for an admin or test customer role until production is on.
- **CFG-7 (Must)** The additional-fee fields carry a small info box: charging customers a fee for a payment method
  may be against GoPay's terms and conditions; the merchant should check them before setting a non-zero fee and uses
  the setting at their own risk. The plugin does not block a non-zero value. The README repeats the note.

### 6.5 Quick setup

A separate page that takes a merchant from a freshly installed plugin to a working payment option, one step at a
time. It holds the instructions, so the configuration page does not have to.

- **QS-1 (Must)** The steps, each with a short explanation of what is needed and where to get it:
  1. Environment and credentials: where GoPay shows the GoID, Client ID and Client Secret; the credentials are
     checked before the next step.
  2. Currencies: which ones the GoPay contract covers, and what happens with the others (CUR-3).
  3. Checkout: the option's name, description, logo and payment method logos.
  4. Alerts: e-mail and SMS.
  5. Things done at GoPay, not in the plugin: which payment methods are offered and how to switch one off (CHK-8),
     activating Apple Pay (CHK-9), and, optionally, asking GoPay for webhooks, with the address and event types
     ready to copy (NOT-4).
  6. Result: the checklist (section 6.2), activating the payment option in nopCommerce and, in the test environment,
     making a test payment with GoPay's test cards.
- **QS-2 (Must)** Quick setup can be left at any step; what was saved stays saved.
- **QS-3 (Must)** It can be run again at any time from the "Repeat quick setup" link. It then starts from the
  current values and changes nothing until a step is saved.
- **QS-4 (Must)** Everything it sets can also be set on the configuration page. It adds no setting of its own.

### 6.6 Technical details

For developers, integrators and support. Reached from the Advanced part of the configuration page; nothing on it is
needed for everyday use, and nothing about the connection is kept from it.

- **TEC-1 (Must)** The page shows, for each configured environment:
  - plugin version, the GoPay documentation release it was checked against, nopCommerce version;
  - the API address in use, GoID, Client ID, whether a Client Secret is stored;
  - the permissions GoPay granted, when access was last obtained and when it runs out;
  - the exact return, notification and webhook addresses the plugin gives to GoPay;
  - event log: whether the task is on, its last run and result, the last event read, how many were processed;
  - notifications and webhooks: when the last ones arrived, which signing keys are known, the last one refused and
    why;
  - the last exchanges with GoPay: time, what was asked, GoPay's status and how long it took, and GoPay's error
    answer in full. With the debug log on, the full exchange (LOG-3).
- **TEC-2 (Must)** Buttons: "Test the connection", "Read the event log now", and "Copy everything as text" for a bug
  report.
- **TEC-3 (Must)** No secret is ever shown or copied: not the Client Secret, not access tokens, not the per-payment
  secret GoPay returns.

### 6.7 Several stores

Several stores in one nopCommerce installation. The known limits are in the README.

- **MS-1 (Should)** Every setting can be set once for all stores or overridden per store, using nopCommerce's
  standard store selector. Each store can have its own GoPay account, environment and options. Checkout, return,
  notification, webhook, event log and refund always use the settings of the store the order belongs to, whichever
  store's domain or admin the request came through.
- **MS-2 (Should)** A customer of one store cannot see or pay an order of another store.
- **MS-3 (Should)** Stores that share one GoID work too: a signal is matched to its order by the payment, not by the
  address it arrived at.

---

## 7. Refunds, alerts and logs

### 7.1 Refunds

- **REF-1 (Must)** The merchant can refund a paid order in full or in part with nopCommerce's standard Refund and
  Partial refund buttons. Several partial refunds are possible until their sum reaches the paid amount.
- **REF-2 (Must)** GoPay never completes a refund at once: it accepts the request and settles it later. After the
  click the merchant is told that the refund was requested, the order shows it as requested with GoPay's refund ID,
  and the order becomes refunded or partially refunded when GoPay confirms it. An accepted request is told as a
  success, not as an error: no red message, no "Unable to refund" note and no error in the system log. The order is
  not changed, and nopCommerce's refund event and e-mails do not follow, until GoPay confirms the refund. The
  "Partial refund" window closes as after any successful refund. A request that was not sent, was refused, or of
  which it is not known whether GoPay took it, stays an error (REF-4).
- **REF-9 (Must)** Only "Refund" and "Partial refund" of orders paid with GoPay are handled by the plugin, after
  nopCommerce's own checks. Every other operation on orders, and the refunds of other payment methods, stay with
  nopCommerce, or with a plugin that took over nopCommerce's order processing before this one. When another plugin
  takes it over after this one, an accepted request is shown as nopCommerce's error again, and the order is still
  not changed before GoPay confirms the refund.
- **REF-3 (Must)** If GoPay later reports that the refund failed, the order is left as it was, the note says so, and
  the merchant is alerted. The merchant can request the refund again.
- **REF-4 (Must)** When GoPay refuses a refund request, the merchant sees why in plain words, followed by GoPay's
  own answer: HTTP status, error name, message and detail (ORD-5). Known cases: the payment is not in a refundable
  state; the amount would exceed what was paid; a card payment can at first only be refunded in full, and partly
  only once the card company has processed it (the message says to refund in full or try later). No answer, an error
  on GoPay's side and an answer that cannot be read are not refusals: the merchant is told that it is not known whether
  GoPay took the request, and to look before repeating it. One refund of an order is requested at a time.
- **REF-5 (Must)** A refund made directly in the GoPay account shows up on the order with the same result as a
  refund made from nopCommerce.
- **REF-6 (Must)** No refund is ever counted twice, whichever way the confirmations arrive. Refunds are told apart
  by GoPay's refund ID.
- **REF-7 (Must)** A refund goes out in the currency the payment was charged in. A full refund returns exactly the
  charged amount. When the charged currency differs from the one the merchant enters the partial amount in, the
  amount is converted with the rate recorded for the payment (CUR-3), and the merchant sees the converted amount.
- **REF-8 (Must)** nopCommerce's offline buttons ("mark as paid", "refund offline") stay available and do not
  contact GoPay.

Refunds always go back to the method the customer paid with; GoPay offers no other route.

### 7.2 Alerts

The merchant is alerted when a human must act:

- credentials rejected by GoPay;
- payments cannot be created repeatedly, or GoPay refuses a currency (CUR-5);
- a payment does not match its order, or the amount paid is not the order's total (ORD-2);
- money received for a cancelled order (EDG-1) or a second payment for a paid order (EDG-2);
- a refund failed after it was requested (REF-3);
- the event log could not be read for a longer time (NOT-3).

Channels:

- **ALR-1 (Must) System log — always.** One entry per alert in nopCommerce's system log, written through
  nopCommerce's own logger (`Nop.Services.Logging.ILogger`), at warning or error level, starting with the fixed,
  documented prefix `[GoPay] Alert` and naming the store, the order and the GoPay payment. This is the channel other
  tools build on: anything that forwards nopCommerce's system log picks these alerts up without the plugin knowing
  it exists. The prefix and the levels are part of the plugin's documented behaviour and do not change between
  versions without a changelog entry.
- **ALR-2 (Should) E-mail.** Switchable, to a configurable address; default the store's default e-mail account.
- **ALR-3 (Should) SMS.** Switchable, to a configurable phone number. Sent through nopCommerce's own SMS service, so
  through whichever SMS provider plugin the shop has active (nopCommerce 5.00 ships one for Twilio). With no active
  provider nothing is sent and nothing fails. The text is short and carries no personal data.
- **ALR-4 (Must)** A channel that fails never affects the payment being processed or the other channels.
- **ALR-5 (Must)** Alerts for the same cause are not repeated for every customer.
- **ALR-6 (Must)** Every alert carries GoPay's own values next to the plain sentence (ORD-5).

### 7.3 Logs

- **LOG-1 (Must)** Failures go to nopCommerce's system log with enough to find the order and the GoPay payment,
  including GoPay's full error answer. Every entry the plugin writes starts with `[GoPay]`.
- **LOG-2 (Must)** Client Secret, access tokens and the per-payment secret GoPay returns never appear in logs, order
  notes, error messages or pages. The per-payment secret is not stored at all.
- **LOG-3 (Must) Debug log.** A switch in the Advanced part. While it is on, every request the plugin sends to GoPay
  and every answer, and every notification and webhook that arrives, is recorded so that unexpected behaviour can be
  analysed afterwards: time, address, status, duration and content, with secrets removed and customer contact data
  masked. The record is kept for a limited time and size, not for ever, and is readable from Technical details
  (TEC-1).

---

## 8. Install, update, uninstall

- **INS-1 (Must)** Installable through nopCommerce admin ("Upload plugin or theme") from one zip file, with no manual
  file copying.
- **INS-2 (Must)** Equally installable from source, the way nopCommerce's own plugins are built: the plugin's project
  placed among the solution's plugins (for example as a git submodule), built together with the shop, its output
  copied into the shop's plugin folder by the build, and the plugin then listed in admin as a local plugin to
  install. Both ways give the same plugin.
- **INS-3 (Must)** Installing adds texts, default settings, the scheduled task for the event log and whatever
  storage the plugin needs. A newer plugin version brings its own new texts and settings on update without losing
  the merchant's configuration, edited texts or the name the merchant gave the payment option.
- **INS-4 (Must)** Uninstalling removes settings, texts, the scheduled task and anything else registered in the
  shop. The record of payments per order is kept by default, so a reinstall still knows them; orders and their notes
  are never touched.
- **INS-5 (Must)** The plugin lives next to any other payment plugin. It never touches an order paid through
  another one.

## 9. Qualities

- **Q-1 Platform (Must)** nopCommerce 5.00 on .NET 10, every database nopCommerce supports, default theme and themes
  that follow its markup. No changes to nopCommerce core or theme files.
- **Q-2 GoPay API (Must)** GoPay Payments API v4 only (version 4.0), called by the plugin's own client; GoPay
  publishes no .NET library for it. The v4 documentation still changes often, so the parts that talk to GoPay are
  kept separate from checkout and order handling, and every release states which v4 documentation release it was
  checked against.
- **Q-3 Robustness (Must)** Unknown values from GoPay (states, event types, extra fields) never break anything. Calls
  to GoPay have time limits. A slow or failing GoPay never blocks other parts of the shop.
- **Q-4 Respect for GoPay (Must)** Access is requested from GoPay only when needed and reused while valid
  (15 minutes). The only call made on a schedule is the event-log read (NOT-3).
- **Q-5 Security (Must)** Only the shop's own data decides amounts, orders and owners. Card data never touches the
  shop. All traffic with GoPay is HTTPS. Webhook signatures are checked. Admin functions require the payment-methods
  permission.
- **Q-6 Privacy (Must)** The documentation lists exactly which customer data goes to GoPay and why, so the merchant
  can reflect it in the shop's privacy notice.
- **Q-7 Languages (Must)** Every text a customer or merchant sees is a nopCommerce language resource, shipped in
  English and Czech.
- **Q-8 Tests (Must)** Automated tests cover the GoPay client against recorded answers, the state handling of
  section 5 including repeated and simultaneous signals, signature checking, the amount and currency rules, and
  refunds. Before each release a fixed scenario is run in GoPay's sandbox, in multi-step and in one-page checkout: a
  card payment, a declined payment, an abandoned payment, an expired payment, a bank transfer paid later, a full
  and a partial refund.
- **Q-9 Code quality (Must)** Follows nopCommerce's coding standards and conventions so that it reads like a
  first-party plugin; no compiler warnings.
- **Q-10 Documentation (Must)** README covering: what it does, requirements, both ways to install, GoPay account
  setup, configuration, how orders and payments behave, refunds, several stores, data sent to GoPay, known limits,
  troubleshooting, how to build and test. A changelog. Bugs and questions go to the repository's GitHub issues.
  Security problems go through GitHub's private vulnerability reporting, which is switched on for the repository and
  described in a `SECURITY.md`.
- **Q-11 Releases (Must)** The plugin is released on GitHub. Each release is a tagged version whose ready-to-upload
  zip is built and attached by GitHub Actions; nobody builds a release by hand.

## 10. Out of scope

Later, not in version 1.0 or 1.1:

- **Paying on the shop page.** API v4 lets the shop show GoPay's card form, Apple Pay, Google Pay and QR payment on
  its own page instead of sending the customer to the gateway. It is a feature of its own, with its own setup for
  Apple Pay and Google Pay.
- **Preselecting or limiting the methods on the gateway, and choosing its language** — when GoPay adds them to v4.
- **Saved cards, recurring payments, payment links.** All three exist in v4.
- **Pre-authorisation.** v4 lists the state but documents no way to capture or release.
- **GoPay's certification for plugins.** Optional; its present checklist is written for API v3.

Not part of the plugin at all:

- Any change to nopCommerce core, the theme, or other plugins.
- Cancelling unpaid orders (section 5.6).
- What GoPay offers only in its older API v3: account statements, order lines sent to GoPay.
- The merchant's own obligations towards GoPay: contract, logos and legal texts on the shop. The README points to
  them.
