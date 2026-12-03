# Changelog

All notable changes to this plugin are documented in this file. The format is based on
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

Each release states the nopCommerce version it supports and the release of GoPay's Payments API v4 documentation it
was checked against.

Two things are listed here whenever they change, because shops depend on them:

- **The alert contract.** The system-log prefixes `[GoPay]` (every entry) and `[GoPay] Alert` (alerts), the alert
  codes, their log levels and the order of the parts of an alert entry are documented behaviour (README, "Alerts").
  Tools that forward the system log rely on them.
- **Default texts.** An update adds texts that are missing and never overwrites existing ones, so a changed default
  text does not reach a shop that already has the old one. Changed texts are listed with their resource names.

## [1.1.0] - 2026-12-03

- nopCommerce 5.00 (.NET 10), built and tested against `release-5.00.1`.
- GoPay Payments API v4, checked against documentation release 5.2.0 of 27 October 2026.

### Added

- Checklist item: stores that share a GoID with different credentials.
- Payment method logos under the description of the payment option in checkout: Visa, Mastercard, Maestro, Apple Pay,
  Google Pay, bank transfer. Setting "Payment method logos" (Checkout part, quick setup step 3); default Visa and
  Mastercard, also in an updated shop. The SVG files come from Shopify's payment_icons (MIT), see
  `Content/payment-logos/NOTICE.txt`.

### Changed

- An accepted refund request ("Refund", "Partial refund") is no longer shown as an error. The order page shows a
  green message with the amount and GoPay's refund ID, the "Partial refund" window closes, the order gets a note
  "Refund … was requested", and nopCommerce writes no "Unable to refund order" note and no error to the system log.
  To do this the plugin puts itself in front of nopCommerce's `IOrderProcessingService` for these two calls of GoPay
  orders; a plugin that replaces that service after this one brings the old red message back (README, "Refunds").
- A refund request that was not sent, was refused, or whose outcome is not known is logged by the plugin: the Error entry of the system log now
  starts with `[GoPay] Unable to refund order` or `[GoPay] Unable to partially refund order`, instead of
  nopCommerce's `Error refunding order #`.
- New texts `Plugins.Payments.GoPay.Refund.Accepted`, `Plugins.Payments.GoPay.Refund.Accepted.Converted` and
  `Plugins.Payments.GoPay.Refund.Note.Requested`. They replace `Plugins.Payments.GoPay.Refund.Requested` and
  `Plugins.Payments.GoPay.Refund.Requested.Converted` ("Refund requested at GoPay — this is not a failure …"), which
  are no longer used and stay in an updated shop unchanged.
- Alert `payment-mismatch` is also raised when the amount paid differs from the total of the order, because the order
  was changed after its payment was created. The order is marked as paid as before.
- Alert `credentials-rejected` is also raised when the checklist, "Test the connection", saving unchanged credentials or
  the cancellation of a payment learns of the rejection.
- Alerts about an account that only one store uses carry that store and follow its alert settings.

### Fixed

Refunds:

- After an offline refund, or after the total of the order was changed, refunding the rest of the order sent GoPay
  everything left of the payment. It sends the amount asked for.
- A partial refund was rounded to the cash rounding of the currency.
- An error on GoPay's side and an answer that cannot be read were told as a refusal ("Nothing was changed").
- Two refund requests at the same moment (a double click) were both sent.
- A settled refund of an order whose total had been raised was recorded as a refund of the whole order.

Orders:

- A merchant text that was missing in a language, or had a broken placeholder, kept orders unpaid or notes unwritten.
  The built-in English text stands in.
- The next payment of an order that was cancelled, paid, refunded and restored left the order unpaid and raised
  `second-payment`.
- An order whose marking as paid was cut off (a restart of the shop) stayed pending, without events and e-mails.
- A paid order written over by nopCommerce's auto-cancel raised no alert.
- "Retry payment" created a second payment without asking GoPay whether the first was under way or paid.
- "Pay again" ignored the limits of the plugin to customer roles and stores.
- A payment that waits for its result and can no longer be checked blocked paying again for ever.
- An order could be placed in a currency that cannot be charged by changing the currency on the confirm page.
- Deleting an order did not cancel its untouched payment at GoPay.
- Opening an unpaid order did not check a payment that was paid and had not reached the order.
- Notes about a payment said that a paid or cancelled order can be paid again.
- A slow check of an opened order could put back the stored state of another payment.

Connection:

- Credentials without one of the permissions were accepted, and every call failed. Only the granted permissions are
  asked for.
- Answers 408, 429, 3xx and answers that cannot be read counted as rejected credentials.
- Rejected credentials became "not checked" when they were saved unchanged while GoPay did not answer.

Admin:

- nopCommerce's "Edit" window of the plugin switched off the notice about the fallback currency and the block on the
  order page. An update switches them on again.
- Vendors saw the GoPay block of an order.
- The GoPay block of the order page did not stay folded away.
- "GoPay technical details" showed English names of values in every language, and dates in the calendar of the admin's
  language. The text for a bug report stays English.
- A language added to the shop after the plugin had no texts of the plugin.
- The checklist warned about a fallback currency that is not published.
- An update reset the standard "Friendly name" of the plugin (the "Edit" window, the list of payment methods) to
  "GoPay": nopCommerce keeps it in `plugin.json`, which the upload replaces. The plugin keeps a copy and writes it back.
  Version 1.0.0 kept no copy: after the update from it, enter the name once more.

Alerts and webhooks:

- E-mail alerts without an address went to the e-mail account of the message template, not to the default one.
- An SMS the provider did not send was not logged.
- A failed request for GoPay's signing keys dropped the keys that were held.
- A webhook without a payment identifier kept the event of the event log from being processed.
- Text from a webhook that failed the signature check went into the system log unchanged.

## [1.0.0] - 2026-12-02

First release.

- nopCommerce 5.00 (.NET 10), built and tested against `release-5.00.1`.
- GoPay Payments API v4, checked against documentation release 5.2.0 of 27 October 2026.

### Added

- Payment option for multi-step and one-page checkout with a redirect to GoPay's hosted gateway.
- Accepted currencies (CZK, EUR, PLN, USD, GBP, HUF, RON) and an optional fallback currency for customers shopping
  in any other currency.
- Order sync by the customer's return, GoPay's notification, the schedule task "Read event log (GoPay plugin)",
  signed webhooks, and a status check when an order is opened. The order is marked as paid once, whatever number of
  signals arrive.
- Result pages for the customer and paying an unpaid order again.
- Cancelling an untouched GoPay payment when its order is cancelled.
- Full and partial refunds with nopCommerce's standard buttons, recorded on the order when GoPay confirms them.
  Refunds issued in the GoPay account are recorded the same way.
- Alerts to the system log, by e-mail (message template `GoPay.Alert`) and by SMS. Alert codes and levels:

  | Code | Level |
  | --- | --- |
  | `credentials-rejected` | Error |
  | `payment-create-failing` | Error |
  | `currency-refused` | Error |
  | `payment-mismatch` | Error |
  | `paid-order-cancelled` | Error |
  | `second-payment` | Error |
  | `refund-failed` | Error |
  | `event-log-unreadable` | Warning |

- Configuration page with a checklist, quick setup in six steps, "GoPay technical details" page, debug log.
- "GoPay payments" block on the admin order page with the button "Check status with GoPay now".
- Settings that can be overridden per store.
- Texts in English and Czech.
- Plugin icon in the admin lists: the GoPay symbol.

[1.1.0]: https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce/releases/tag/v1.1.0
[1.0.0]: https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce/releases/tag/v1.0.0
