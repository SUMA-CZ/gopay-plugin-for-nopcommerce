# Security policy

## Supported versions

Security fixes are made for the latest release.

## Reporting a vulnerability

Do not open a public issue for a security problem.

Report it through GitHub's private vulnerability reporting:

1. Open the [Security tab](https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce/security) of the repository.
2. Click "Report a vulnerability".
3. Describe the problem. The report is visible only to you and the maintainers.

Please include:

- the plugin version and the nopCommerce version;
- what an attacker can do, and what they need for it (an anonymous visitor, a customer account, an admin account);
- the steps to reproduce it.

Never include a Client Secret, an access token or real customer data. The text from "Copy everything as text" on the
"GoPay technical details" page contains no secrets and can be attached.

## Scope

In scope is the code of this repository, for example:

- an order marked as paid, refunded or otherwise changed without GoPay confirming it;
- a webhook accepted without a valid signature;
- a secret (Client Secret, access token, per-payment secret) appearing in a page, a log, an order note or an e-mail;
- one customer seeing or paying another customer's order;
- an admin function of the plugin usable without the permission to manage payment methods.

Out of scope here:

- GoPay's gateway and API. Report those to GoPay.
- nopCommerce itself. Report those to the nopCommerce team.

Bugs that are not security problems go to the
[GitHub issues](https://github.com/SUMA-CZ/gopay-plugin-for-nopcommerce/issues).
