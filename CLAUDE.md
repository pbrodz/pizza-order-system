# Pizza-Driven Development: take-home exercise

Paul's 3-hour take-home for a Senior Software Developer role. AI tools are allowed and expected. The reviewers grade correct pricing, a defensible order lifecycle, judgment about scope, and evidence that Paul verified what the AI produced. They do not grade visual design.

The assignment text is NOT in this repo (it is the company's material). Everything needed is below. Keep it that way: do not paste the assignment into the repo.

## What to build

A pizza order system:

- **Pizza.Pricing**: class library. Menu data, promo rules, calculator. Referenced by both apps, which is why the totals always match.
- **Pizza.OrderService**: ASP.NET Core minimal API, SQLite storage. A separate process from the builder.
- **Pizza.Builder**: command-line app. Holds a draft order and recalculates the total after every command. Commands: add, remove, modify, tip, promo, describe, submit, status, update, cancel.
- **Pizza.Tests**: xUnit. Pricing, promos, retries, the cancel race.

Stack: C# / .NET 10, SQLite, xUnit. `docker compose up` for the service is optional and goes last.

## Build order

1. Pizza.Pricing plus its tests (the part graded hardest).
2. Pizza.OrderService plus lifecycle tests.
3. Pizza.Builder.
4. README (run commands, API with examples, Assumptions, design write-up, AI usage note, test rationale, cut list).
5. Docker, only if time allows.

## Pricing rules (implement as written)

| Item | Price |
|---|---|
| Small / Medium / Large | $5 / $7 / $12 |
| Basic topping | 8% of the base pizza price |
| Premium topping | 11% of the base pizza price |
| Tax | 6.5% |

- Basic toppings: pepperoni, sausage, extra cheese, onions, black olives, green peppers.
- Premium toppings: bacon, chicken, garlic, artichoke hearts, sun-dried tomatoes, pineapple.
- Promos: ILOVEPIZZA = 10% off the pre-tax total. SAVE5 = $5 off if the pre-tax total is over $20. SAVE5 cannot be combined with ILOVEPIZZA.
- Tip: dollars or a percentage of the total bill.
- All amounts are dollars and whole cents.

## Decisions already made (record each in the README Assumptions section)

**Money and order of calculation**
- Integer cents everywhere. No floating point.
- Round half-up (away from zero) only where a fraction can arise: promo discount, tax, percentage tip.
- Topping prices are derived per size, never stored as constants. Basic: $0.40 / $0.56 / $0.96. Premium: $0.55 / $0.77 / $1.32. All whole cents.
- Order: subtotal, then promo discount, then tax on the discounted amount, then tip. The tip is not taxed.
- Percentage tip is a percent of the bill after discount and tax. The README names the two alternatives (before discount, before tax).

**Menu and order shape**
- At least 1 line item. Each line: size, whole quantity of at least 1, zero or more toppings. At most 20 pizzas in total across the order.
- No duplicate toppings on one pizza. No separate topping cap (the menu has 12).
- Pizza base and sauce are not modeled.
- The menu lives in the shared pricing library as data. Adding a size, topping or topping category must not change the pricing logic. No menu endpoint (cut list).

**Tip**
- Dollars or percent, never both and never neither. Zero is valid.
- Rejected with a clear message: negative, non-number, percent above 100, dollars above $100.00, more than two decimal places in dollars, a tip on an empty order.

**Promos (data, not code)**
- Each promo declares: code, how it computes a discount, an eligibility condition, and the set of promo codes it conflicts with. The engine knows nothing about promos by name.
- Conflict check runs when a code is entered, by presence, whether or not the discount would apply. Either side declaring the conflict is enough.
- Eligibility is re-checked on every recalculation. An ineligible code stays on the order, gives a $0 discount, and produces a message. Example: "SAVE5 needs an order over $20.00."
- SAVE5: strictly over $20.00, tested on the subtotal before discount. Exactly $20.00 does not qualify.
- Submitting with an ineligible code is allowed. The order is accepted with no discount.
- Unknown code: refused with a clear message. Same code twice: no-op. Codes are case-insensitive and trimmed.
- The server re-validates conflicts and eligibility on every submit and update. Conflicting codes get a 422.
- Promo expiry dates and an Exclusive flag (conflicts with everything) are not built. Name them in the design write-up as extension points.

**One total**
- The total the customer sees while building must equal the total the restaurant charges. One pricing function, called on every change. Tip defaults to $0 and promo to none until set.
- The builder shows a breakdown: subtotal, discount, tax, tip, total.
- The service recomputes from its own menu on submit and update and ignores any client total.
- Order description: generated on request from the current state, never stored. Each line shows quantity, size, toppings (sorted alphabetically), then the total.

**Payment**
- None modeled. Totals are informational. The customer pays at pickup.

## Order service API

| Method | Route | Behavior |
|---|---|---|
| POST | /orders | Header `Idempotency-Key` required. Service generates the order ID. 201 with ID, status, total, version. A replay returns 200 with the existing order. |
| GET | /orders/{id} | Status, contents, total, version. |
| PUT | /orders/{id} | Full replacement body, requires `If-Match` version. Only while Not Started, else 409 with the current status. |
| DELETE | /orders/{id} | Cancel. Only while Not Started, else 409 with the current status. Sets terminal status Cancelled and keeps the row. |
| POST | /kitchen/orders/{id}/advance | Simulated kitchen. Advances one step: Not Started, Started, Ready for Pickup, Delivered. Skips a Cancelled order. |

Statuses: Not Started, Started, Ready for Pickup, Delivered, plus Cancelled (terminal, added because the spec lists none).

## Lifecycle guarantees (the part they read most closely)

- **Storage**: orders are rows in SQLite with a status column and a version. Not a queue, no Hangfire.
- **Retries**: the client creates ONE idempotency key per submission and reuses it on every retry. The key is a column on the order row with a UNIQUE index. Same key and same payload returns the same order. Same key and a different payload returns 422. Concurrent duplicates are handled by the unique constraint (insert, and on conflict fetch the existing row), not by check-then-insert.
- **Cancel versus kitchen start**: both are a single conditional UPDATE, `... WHERE id = @id AND status = 'NotStarted'`, and the rows-affected count decides who won. Never read, then write. Cancel loses means 409 with the current status. Kitchen loses means it skips the order.
- **Update**: the same conditional update, also `AND version = @version`, bumping the version.
- **Guarantee**: whatever the customer is told is true. A confirmed cancel means the kitchen never starts it. A refused cancel means it has started.
- The check lives in the SQL, not in C# and not in a C# lock, so it stays correct when the service is scaled out. Set a SQLite busy timeout so the second writer waits instead of failing. Assumes a single database (cut list).

## Golden test cases

| Order | Expected total |
|---|---|
| 1 Large, pepperoni | subtotal $12.96, tax $0.84, total $13.80 |
| Same, plus ILOVEPIZZA | discount $1.30, tax $0.76, total $12.42 |
| Same, plus 15% tip | tip $1.86, total $14.28 |
| 2 Large, pepperoni + bacon, ILOVEPIZZA, 15% tip | subtotal $28.56, discount $2.86, tax $1.67, tip $4.11, total $31.48 |
| 2 Large, pepperoni + bacon, SAVE5, no tip | subtotal $28.56, discount $5.00, tax $1.53, total $25.09 |

Also test the edges: subtotal of exactly $20.00 versus $20.01 for SAVE5, both promos together rejected in either order, a tip of 0, and rounding at exact half-cent boundaries.

## Invariants worth testing (explain the choices in the README)

1. Builder total equals service total for random orders (property-style test).
2. Total is never negative and always whole cents.
3. Same idempotency key and payload yields one order, including concurrent submits.
4. Cancel versus kitchen start: exactly one wins, across many concurrent attempts.
5. Update and cancel are refused after Started.
6. Conflicting promos are refused client-side and server-side.
7. Adding a menu item or promo needs no change to calculator code.

## Working rules for this repo

- **Paul owns this submission.** The README's AI usage note needs three honest items: the tools used, one AI output that was rejected or had to be fixed, and one behavior Paul verified himself and how. Never invent these.
- Keep `docs/AI-USAGE-LOG.md`. When you produce something Paul rejects or you have to fix, append a dated entry saying what it was and why. Do not write entries about verification Paul has not done.
- For each invariant above, run it and show Paul the result. Ask Paul to verify at least one behavior himself (for example, break the conditional update and watch the cancel-race test fail), and let him describe it in his own words.
- Commit in small stages with meaningful messages (pricing library, tests, service, lifecycle, builder, README). Commit history is part of the judgment score.
- Prefer a small, correct solution over breadth. Keep a running cut list in the README: no menu endpoint, no key expiry, single-database assumption, no Docker if time ran out.
- Timebox is 3 hours of work. If something does not fit, ship what works and say so.
- Do not add auth, real payments, kitchen or delivery integration, a menu admin UI, or multiple locations.
