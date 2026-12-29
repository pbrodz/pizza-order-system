# Running notes

The live record for this exercise. Append as you go; never delete Paul's entries. At the end this becomes the README's Assumptions, Design write-up, AI usage note and cut list.

If this file and CLAUDE.md disagree, this file wins.

## Assumptions

Every place the spec was ambiguous, and the decision made.

### Scenario and lifecycle

| Topic | Decision |
| --- | --- |
| Order builder client | A command-line app. The spec allows any client and does not grade visual design. |
| Payment | None modeled. The spec excludes real payments, so totals are informational and the customer pays at pickup. |
| Order statuses | Not Started, Started, Ready for Pickup, Delivered, plus a terminal Cancelled (the spec lists none for a cancel). |
| Change and cancel window | Only while the status is Not Started. |
| What an update may change | Anything: size, quantity, toppings, tip, promo code. The total recalculates, and no charge or refund happens. |
| Cancelled status | A cancel sets a terminal Cancelled status and keeps the row, so a retried cancel gets the same answer and the customer can see what happened. |

### Money and pricing

| Topic | Decision |
| --- | --- |
| Money | Integer cents. Round half-up only where a fraction can arise: promo discount, tax, percentage tip. |
| Topping prices | Derived from the base price per size, never stored as constants. Basic: $0.40, $0.56, $0.96. Premium: $0.55, $0.77, $1.32. Every one is whole cents. |
| Order of calculation | Subtotal, then promo discount, then tax on the discounted amount, then tip. |
| Tax base | The subtotal after discount. The tip is not taxed. |
| Percentage tip base | Percent of the bill after discount and tax. Alternatives (before discount, before tax) are named in the README. |
| Price authority | One shared pricing library. The service recomputes on submit and update and ignores any client total. |
| What the customer sees | The final total, with discount, tax and tip included, shown as a breakdown (subtotal, discount, tax, tip, total). Tip defaults to $0 and promo to none until set. |
| Menu | Lives in the shared pricing library as data. No menu endpoint (cut list). |
| Order description | Generated on request from the order's current state, never stored. Each line shows quantity, size and toppings (sorted alphabetically), followed by the total. |
| Rates | Stored as integer basis points (8% = 800, 6.5% = 650), so every rate calculation is integer arithmetic. One helper, `Money.ApplyRate`, does the half-up rounding. |
| Topping price for a future rate | If a new category rate gave a fraction of a cent, the topping price rounds half-up like every other fraction. The current menu never hits this. |
| Order description totals | Each line shows its own line total (quantity times base plus toppings), then the order breakdown and total at the end. |

### Order shape and limits

| Topic | Decision |
| --- | --- |
| Empty order | Cannot be submitted. An order needs at least one line item. |
| Quantity limit | A whole number of at least 1 per line item, and at most 20 pizzas in total across the order. Zero, negative and fractional quantities are rejected with a clear message. |
| Duplicate toppings | Not allowed on one pizza. Extra cheese is already its own topping. |
| Topping cap | No separate cap. With no duplicates, a pizza holds at most the menu's 12 toppings. |
| Pizza base and sauce | Not modeled. The spec prices size plus toppings only. |

### Tip

| Topic | Decision |
| --- | --- |
| Modes | Dollars or percent, never both and never neither. Zero is valid. |
| Caps | Percent: 100% maximum. Dollars: $100.00 maximum, a fixed number so a tip cannot flip between valid and invalid as the order changes. |
| Rejected with a clear message | A negative tip, a non-number, a percent above 100, dollars above $100.00, more than two decimal places in dollars, and a tip on an empty order. |
| Percent precision | A percent tip may have up to two decimal places (12.5% is valid). Stored as basis points. |
| Dollar input format | Digits with up to two decimal places and an optional leading `$`. Parsed by string, not through floating point. `4.500` counts as three decimal places and is rejected. |

### Promo codes

| Topic | Decision |
| --- | --- |
| Model | Promos are data. Each declares its code, how it computes a discount, an eligibility condition, and the codes it conflicts with. The engine does not know any promo by name. |
| SAVE5 threshold | Strictly over $20.00. Exactly $20.00 does not qualify. Tested on the subtotal before any discount. |
| Conflicts | Checked when a code is entered, by presence, whether or not the discount would apply. Either side declaring the conflict is enough. |
| Conflict message | For example "SAVE5 can't be combined with ILOVEPIZZA. Remove ILOVEPIZZA first." |
| Eligibility | Checked on every recalculation. An ineligible code stays on the order and gives a $0 discount plus a message, for example "SAVE5 needs an order over $20.00." |
| Submitting with an ineligible code | Allowed. The order is accepted with no discount, and the customer sees the true total. |
| Unknown code | Refused with a clear message. |
| Same code twice | No-op. |
| Code format | Case-insensitive, with surrounding whitespace trimmed. |
| Server-side enforcement | The service re-validates conflicts and eligibility on every submit and update. Conflicting codes get a 422 with the same message. |
| Expiry dates, Exclusive flag | Not built. Named in the design write-up as extension points. |
| What a promo rule sees | The subtotal before discount and the whole order. A new condition, such as a minimum pizza count, is a new rule class plus data, with no calculator change (covered by a test). |
| Fixed-amount discount on a small order | Never more than the subtotal, so the total cannot go negative. |
| More than one eligible promo | Not possible with today's two codes, which conflict. If a future pair does not conflict, their discounts add up, capped at the subtotal. |

### Service and retries

| Topic | Decision |
| --- | --- |
| Submit | POST /orders. The service generates the order ID and returns 201 with ID, status, total and version. |
| Status | GET /orders/{id}. |
| Update | PUT /orders/{id} with a full replacement body and the version in If-Match. Only while Not Started, otherwise 409 with the current status. |
| Cancel | DELETE /orders/{id}. Only while Not Started, otherwise 409 with the current status. |
| Storage | Orders are rows in SQLite with a status column and a version, not messages in a queue. |
| Kitchen simulation | POST /kitchen/orders/{id}/advance moves the status one step and skips a Cancelled order. No background job library. |
| Idempotency key | The client creates one key per submission and reuses it on every retry. It travels in an Idempotency-Key header. A key is required on submit. It is a column on the order row with a UNIQUE index. |
| Replay, same key and payload | Returns the existing order (same order ID) with 200. |
| Same key, different payload | Rejected with a 422 and a clear message. |
| Concurrent duplicates | Handled by the unique constraint (insert, and on conflict fetch the existing row), not by check-then-insert. |
| Cancel versus kitchen start | Both are a single conditional UPDATE, WHERE the status is still Not Started. The rows-affected count says who won. |
| Update versus kitchen start | The same conditional update, also requiring the version the customer last saw. A stale version gets a 409. |
| Guarantee | Whatever the customer is told is true. If a cancel is confirmed, the kitchen never starts that order. If a cancel is refused, the order has started. |
| Database location | `%LOCALAPPDATA%\PizzaOrderService\orders.db` by default (outside the repo, so outside OneDrive and git). Override with `Database:Path`. `*.db`, `*.db-wal` and `*.db-shm` are git-ignored as a backstop. Tests use a fresh file in the temp folder. |
| SQLite settings | WAL journal mode and a 5-second `busy_timeout` on every connection, so a second writer waits instead of failing. |
| One statement per state change | Insert, update, cancel and kitchen advance are each a single SQL statement using `RETURNING`. A returned row means the change won. When nothing returns, a follow-up read only explains the 404 or 409; it never decides. |
| "Same payload" for a retry | Compared in canonical form: menu spelling, toppings sorted, promo codes normalized and de-duplicated. So `" ilovepizza"` and `"ILOVEPIZZA"` are the same payload. The hash of the original submission is stored separately from the current contents, so a replay after a PUT still matches. |
| Replay after an update | Returns 200 with the order's current state, not the original submission. |
| If-Match format | The version, quoted (`"3"`, as in the ETag) or bare (`3`). Missing is 428 Precondition Required. Not a number is 400. |
| PUT refused | Not Started is checked first: any other status is 409 with that status. A stale version on a Not Started order is 409 with the current version. |
| Retried cancel | Cancelling an order that is already Cancelled returns 200 with the order again. |
| Retried PUT | If the conditional update loses but the stored order already equals the request (canonical form), the PUT returns 200 with the current order, whatever its status, so a retry after a lost response is not a false 409. Exception, Paul's call: a Cancelled order returns 409 even when the contents match, so the customer hears it was cancelled. Different contents still get 409. |
| Kitchen skip | Advancing a Cancelled order, or one already Delivered, changes nothing and returns 409 with the current status. Every state change, including the kitchen's, bumps the version. |
| Tip in the API | `{"dollars": 4.50}` or `{"percent": 15}`, as a JSON number or a string. A number's exact source text is parsed, never converted to a double. |
| Quantity in the API | A JSON whole number. `1.5` or `"2"` is a 422 with the same message the builder shows. |
| Error bodies | `{"message": ..., "errors": [...], "currentStatus": ..., "currentVersion": ...}`, with the fields that apply. |
| Builder commands | `add <qty> <size> [topping, ...]`, `remove <line>`, `modify <line> <qty> <size> [topping, ...]`, `tip <dollars>` or `tip <percent>%`, `promo <code>` or `promo remove <code>`, `describe`, `submit`, `status`, `update`, `cancel`. Toppings are comma-separated because some have spaces (extra cheese). |
| Builder edits | A change is applied only if the resulting order passes `OrderRules`; otherwise the draft stays as it was and the rule's message is shown. The breakdown is recalculated after every command. |
| Removing the last pizza with a tip set | The tip resets to $0 with a message, since a tip on an empty order is not allowed. |
| Builder service settings | `--service-url` or `PIZZA_SERVICE_URL` (default `http://localhost:5203`), `--timeout-seconds` or `PIZZA_TIMEOUT_SECONDS` (default 10). |
| Builder retries | A request with no response (timeout or connection failure) is retried up to 4 attempts, 0.5 s then doubling, with the same key and body. Any HTTP response ends the retries. |
| Builder key lifetime | One key per submission, made when submit starts, kept with a snapshot of the order sent until a 2xx or 4xx. After no answer or a 5xx (which does not say whether the order was saved), the next submit resends the same snapshot with the same key; edits made meanwhile are not included and the builder says so. |
| Builder after submit | Shows the service total and flags any mismatch with the local total; the service total is what is charged. Submit again is refused until the order is cancelled; after a cancel, submit starts a new submission with a new key. |
| Builder update wording | The service answers 200 when the order already matches the draft. The builder says "Updated" only when the response is Not Started at the next version; otherwise it says nothing changed and shows the status. |

## Design write-up seeds

Paul rewrites these in his own words for the README (about one page).

1. **Money and where pricing lives.** Integer cents with half-up rounding at the three places a fraction can appear. One shared pricing library used by the builder and the service. The service is authoritative and recomputes on submit.
2. **Extensibility.** Sizes, toppings, categories and promos are data. A promo declares its own eligibility condition and conflict set, so a new promo with its own conditions needs no change to the calculator. An Exclusive flag and expiry dates are natural extensions.
3. **Lifecycle.** Retry after a timeout: one idempotency key per submission, enforced by a unique constraint, replay returns the original order. Cancel at the moment the kitchen starts: one atomic conditional update decides the winner, and the loser learns it lost. Guarantee: what the customer is told is true.
4. **Cut and next.** See the cut list below.

## AI usage log

Only real entries. Never invent one.

| Date | Tool | What it produced | Rejected or fixed, and why |
| --- | --- | --- | --- |
|  |  |  |  |
| 2026-12-28 | Claude Code (Claude Opus 5.5) | Promo eligibility and discount rules whose only input was the subtotal. | Fixed before any tests: a promo such as "3 or more pizzas" would have needed a calculator change, breaking invariant 7. Rules now receive the subtotal and the whole order. |
| 2026-12-28 | Claude Code (Claude Opus 5.5) | Test helper with a static field named `Menu`, the same name as the `Menu` type. | Did not compile (CS0229, ambiguous reference). Renamed to `TheMenu`. |
| 2026-12-28 | Claude Code (Claude Opus 5.5) | `dotnet add package` without a version, which picked the 11.x packages (for .NET 11). | `Microsoft.AspNetCore.Mvc.Testing` 11.x would not restore on net10.0 (NU1202). Pinned both packages to 10.0.16. |
| 2026-12-28 | Claude Code (Claude Opus 5.5) | Race tests that lined up 400 requests with a blocking `Barrier` inside `Task.Run`. | The test run hung past two minutes: every racer blocked a thread-pool thread, so the pool starved. Replaced with an async start gate (`StartGate`). |
| 2026-12-28 | Claude Code (Claude Opus 5.5) | Step 2 summary that split the 107 tests as 65 pricing and 42 service. | Wrong split; the total was right. Paul questioned 66 versus 65. `dotnet test --list-tests` shows 66 pricing and 41 service, and `git diff --stat` shows step 2 changed no pricing code or pricing tests. |
| 2026-12-28 | Claude Code (Claude Opus 5.5) | Builder test expectations with hand-counted column padding, a raw-string literal with too few `$`, and a record comparison holding lists. | Tests failed or did not compile. Rows are now matched by label and amount with a regex; the others were corrected. |
| 2026-12-28 | Claude Code (Claude Opus 5.5) | Builder `update` that always printed "Updated." on a 200. | The real-service lifecycle test showed the service answering 200 for an unchanged draft after the kitchen started (Paul's PUT-retry rule), so the builder claimed an update that did not happen. It now says "Updated" only for a fresh change. |
| 2026-12-29 | Claude Code (Claude Opus 5.5) | `menu` command tests written as hand-built regex patterns, then a `sed` edit to allow Windows line endings. | The `sed` left the patterns broken, so both `menu` tests failed. Replaced them with an `AssertMenuRow` helper that escapes each cell and allows any line ending; fixed before the commit. |

### Verified by Paul himself

| Behavior or invariant | How Paul verified it |
| --- | --- |
|  |  |
| Half-up rounding in `Money.ApplyRate` (experiment 1: truncation) | I commented out the half-up adjustment so the function truncates, then ran `dotnet test`: 11 of 66 failed. Eight were the targeted rounding tests (five ApplyRate cases including a negative one, plus tax, discount and tip at an exact half cent). Two were golden totals (the ILOVEPIZZA cases), and one was the same-code-twice promo test. Three of my five golden totals still passed with rounding broken, because their fractions round down either way. Restored with `git restore` and confirmed 66 of 66 green. |
| Half-up rounding in `Money.ApplyRate` (experiment 2: `>=` to `>`) | I changed `>=` to `>` in the same if. 7 of 66 failed, all exact-half-cent tests in RoundingTests. None of the golden totals caught it, since no golden order lands exactly on a half cent. Restored with `git restore` and confirmed 66 of 66 green. |
| No floating point, promos as data, SAVE5 threshold, tip cap | I checked by search that no floating-point types are used, that promo codes appear only in DefaultMenu.cs, that SAVE5 uses a strict > with tests at 2000 and 2001 cents, and that the $100.00 tip cap is refused at $100.01. |
| Order service lifecycle, by hand against the running service (2026-12-28) | I started the service with `dotnet run` and confirmed it logged the database at `C:\Users\pbrod\AppData\Local\PizzaOrderService\orders.db`, outside OneDrive. From a second PowerShell window I submitted golden case 4 (2 Large pepperoni and bacon, ILOVEPIZZA, 15% tip): 201, status NotStarted, version 1, and the service computed subtotal 2856, discount 286, tax 167, tip 411, total 3148 ($31.48) from a request with no total. Resending with the same Idempotency-Key gave 200 and the same order ID. Advancing it in the kitchen gave 200, Started, version 2. Cancelling it then gave 409, "The order can't be cancelled because it is Started." A second order cancelled while Not Started gave 200, Cancelled, version 2, and advancing that one gave 409, "The order was cancelled, so the kitchen skipped it." This checks each rule one request at a time; the concurrent race is covered by the automated test, not by this check. (Claude drafted this row at my request from the output I pasted in the session.) |
| Cancel versus kitchen start: the race test catches a broken cancel (2026-12-28) | I ran the CancelVersusKitchenStart test and it passed. I changed the cancel in `TryCancelAsync` (`OrderStore.cs`) from `WHERE id = @id AND status = 'NotStarted'` to `WHERE id = @id`, ran the test again, and it failed (1 failed). I restored the file with `git restore` and the test passed again. (Claude wrote this row from my answers in the session.) |
| Builder against the running service, by hand (2026-12-28) | With the service running, I started the builder with `dotnet run --project src/Pizza.Builder`. I typed `add 2 large pepperoni, bacon` (total $30.42), ` promo ilovepizza` with a leading space and lowercase (discount -$2.86, total $27.37), and `tip 15%` (tip $4.11, total $31.48); the breakdown was recalculated after each command. `promo save5` was refused with "SAVE5 can't be combined with ILOVEPIZZA. Remove ILOVEPIZZA first." and the total stayed $31.48. `submit` placed order ea91618ddf2f49cba2140d5827f2a601, NotStarted, version 1. From a third window I advanced it in the kitchen with `Invoke-RestMethod` and got Started, version 2. Back in the builder, `status` showed Started, version 2, service total $31.48, and `cancel` was refused with 409: "The order can't be cancelled because it is Started." (Claude drafted this row at my request from the output I pasted or confirmed in the session.) |
| Order service in Docker, by hand (2026-12-28) | I ran `docker compose up --build -d`; the container started and showed in Docker Desktop. Its log showed `Orders database: /data/orders.db`, `Now listening on: http://[::]:8080` and Hosting environment: Production. From PowerShell I submitted golden case 4 to http://localhost:5203: 201, subtotal 2856, discount 286, tax 167, tip 411, total 3148 ($31.48). Retrying with the same key gave 200 and the same order ID. Advancing it in the kitchen gave Started, version 2, and cancelling it then gave 409, "The order can't be cancelled because it is Started." I ran `docker compose down` then `docker compose up -d`; the output removed the container and network but not the volume, and the new container returned the same order: Started, version 2, total $31.48. (Claude drafted this row at my request from the output I pasted or confirmed in the session.) |

## Cut list

| Cut | Why |
| --- | --- |
| Menu endpoint | The menu lives in the shared library. Not needed for the exercise. |
| Idempotency key expiry | Keys are kept for the life of the order. A real service expires them. |
| Single-database assumption | Atomic updates rely on one database. Multiple writable replicas would need another approach. |
| Promo expiry dates and Exclusive flag | Not in the spec. Extension points only. |
| Real payments, auth, kitchen integration | Excluded by the spec. |
| Docker | Last priority. Mark here if skipped. |
| Order list and search | Only GET by ID. |
| Builder cannot reload an order | The builder only knows orders submitted in its own session; there is no command to load an order by ID. |
