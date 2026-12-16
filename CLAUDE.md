# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

nopCommerce 5.00 payment plugin (`Payments.GoPay`, .NET 10) for GoPay's Payments API v4. `README.md` is the user
documentation. `SPEC.md` holds the requirements; IDs in comments such as `RET-1` or `CHK-4` refer to it.

## Commands

The plugin builds only against nopCommerce's source (tag `release-5.00.1`) with the .NET 10 SDK. Warnings are errors.

Build, all tests without the `Sandbox` category, and the zip, in one step. Replaces
`src/Plugins/Nop.Plugin.Payments.GoPay` and `src/Tests/Nop.Plugin.Payments.GoPay.Tests` in the checkout with copies of
this repository's projects:

```sh
build/ci.sh <nopCommerce checkout> [output folder]
```

Single steps:

```sh
# build the plugin from anywhere
dotnet build Nop.Plugin.Payments.GoPay/Nop.Plugin.Payments.GoPay.csproj -p:NopSrcDir=<nopCommerce checkout>/src

# tests: the test project has to lie in <nopCommerce checkout>/src/Tests (build/ci.sh puts it there)
cd <nopCommerce checkout>
dotnet test src/Tests/Nop.Plugin.Payments.GoPay.Tests/Nop.Plugin.Payments.GoPay.Tests.csproj \
    --filter "FullyQualifiedName~QuickSetupTests&TestCategory!=Sandbox"

# zip for upload in admin
build/package.sh <nopCommerce checkout>/src [output folder]
```

Tests of the category `Sandbox` call GoPay's sandbox and need `GOPAY_TEST_GOID`, `GOPAY_TEST_CLIENT_ID` and
`GOPAY_TEST_CLIENT_SECRET`. The full suite takes a few minutes.

## Architecture

Three layers in one assembly; a lower one never references a higher one:

1. `Services/Api/` — the GoPay client. Knows GoPay only, no nopCommerce order types. Credentials are passed per call.
   GoPay's states and event types stay the strings GoPay sent; unknown values pass through.
2. `Services/` — order sync.
3. Root, `Controllers/`, `Components/`, `Factories/`, `Models/`, `Views/` — payment method, admin and customer pages,
   notification and webhook endpoints.

**One status check.** `GoPaySynchronizer.SynchronizeAsync` is the only code that changes an order because of GoPay.
The customer's return, notification, event-log task, webhook, opened order and admin button all lead to it. It asks
GoPay, compares the answer with the stored `GoPayPayment` row and applies each effect.

**Exactly once.** Before an effect, `GoPayClaimService` inserts a row with a unique key (`paid:{orderId}`,
`refund:{refundId}`, …). The unique index is the guarantee, across requests and app instances. Never apply an effect
without a claim.

**Refunds are asynchronous.** A refund request only stores a `GoPayRefund` row and returns an "error" text to
nopCommerce on purpose; the order changes when the status check sees the refund settled.

**Settings** (`GoPaySettings`) are never injected. `GoPaySettingsProvider` loads them for an explicit store: the
order's store for an existing order, the current store in checkout, the selected scope in admin. A payment keeps its
own store, environment and GoID.

**Checkout never calls GoPay** to decide whether the option is offered; it reads stored state (`GoPayAccountState`).

**Admin forms.** The configuration page and quick setup share partial views (`Views/Admin/_*Fields.cshtml`,
`_Webhooks.cshtml`) with model `ConfigurationModel`; quick setup renders them with `for="Configuration"`. Each quick
setup step saves only its own values, through the configuration page's validation and save
(`MergeQuickSetupStepAsync`). It shows no store override checkboxes: a saved step overrides all its values.

**Checklist.** Every known misconfiguration is an `IGoPayChecklistItem`, registered in `NopStartup` with
`AddChecklistItem` and covered in `ChecklistItemTests`. Never register one interface twice with an implementation type:
nopCommerce's system warnings report it as overridden by several plugins (`DependencyInjectionTests`).

## Rules that are easy to break

- Client Secret: the input is always empty and never bound to the model (nothing stored or posted goes back to the
  browser), and `type="text"`, so that browsers do not offer to store it. Tests check this in the view source.
- `payment_secret` and access tokens are never stored or logged. Redaction is in `GoPayRedactor`.
- System log: every entry starts with `GoPayDefaults.LogPrefix` (`[GoPay]`), alerts with `[GoPay] Alert [code]:`. The
  prefixes, codes, levels and order of the parts are a documented contract; a change needs a changelog entry.
- Texts: `Localization/en.json` and `cs.json` must have the same keys, and every field label needs a `.Hint`. Updates
  only add missing texts and never overwrite, so a changed default text does not reach installed shops; list it in
  `CHANGELOG.md`.
- Tables survive uninstall. A schema change goes into an Update migration **and** into the installation migration
  (see the comment in `SchemaMigration`).
- Tunable numbers are constants in `GoPayDefaults.cs`, not settings.
- `plugin.json` and the `.csproj` carry the same version; the release tag is `v<version>`.
- A behaviour change updates `README.md` and `SPEC.md` too.

## Tests

NUnit, Moq, AwesomeAssertions. `GoPayTest` runs on nopCommerce's `BaseNopTest`: real services on one shared in-memory
SQLite database, so tests do not run in parallel and each creates its own orders. Plugin classes are built by
`GoPayTestContext`; call `Use` / `Mock` before the first `Get`, and answer for GoPay with `Context.Http`. Views are
not rendered: they are compiled and their source is checked (`ConfigurationViewTests`), so moving markup between views
can fail tests.
