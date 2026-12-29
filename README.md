# Pizza order system

A pizza order system in C# / .NET 10, with three parts:

| Project | What it is |
| --- | --- |
| `src/Pizza.Pricing` | Class library: the menu as data, promo rules as data, order rules and the one pricing function. Both apps reference it, so the total the customer sees while building is the total the restaurant charges. |
| `src/Pizza.OrderService` | ASP.NET Core minimal API with SQLite storage. Takes orders, updates and cancels them, and runs a simulated kitchen. A separate process from the builder. |
| `src/Pizza.Builder` | Command-line app. Holds a draft order, recalculates the total after every command, and talks to the service. |
| `tests/Pizza.Tests` | xUnit tests for all three: pricing, promos, retries, and the cancel-versus-kitchen race. |

## Run it

You can run the project in either of two ways. Pick one:

| You have | Follow |
| --- | --- |
| The .NET 10 SDK | The `dotnet` commands below. `global.json` pins SDK 10.0.300 or a later 10.0 feature band. |
| Docker with Compose | [Run in Docker](#run-in-docker). It runs the service, the builder and the tests without installing .NET. |

Run every command from the repository root.

Each command in this section was run in Git Bash on Windows 11 on 2026-12-28, and the output shown is from those runs.

### Run the service

```
dotnet run --project src/Pizza.OrderService
```

The service listens on `http://localhost:5203`, set in `Properties/launchSettings.json`. On startup it logs where the database is:

```
Orders database: C:\Users\<you>\AppData\Local\PizzaOrderService\orders.db
Now listening on: http://localhost:5203
```

The database lives outside the repository by default, in `%LOCALAPPDATA%\PizzaOrderService\orders.db` on Windows. The service creates the file and the table on first start. To put it somewhere else, set `Database__Path`, or pass `--Database:Path <file>` after `--` on the `dotnet run` line.

### Run the builder

Start the service first, then in a second terminal run:

```
dotnet run --project src/Pizza.Builder
```

To point it at another service, pass `--service-url`, or set `PIZZA_SERVICE_URL`:

```
dotnet run --project src/Pizza.Builder -- --service-url http://localhost:5203
```

The request timeout is 10 seconds by default. Change it with `--timeout-seconds` or `PIZZA_TIMEOUT_SECONDS`.

The builder prints its commands and the menu, then waits at a `pizza>` prompt. A session that builds and submits golden case 4:

```
pizza> add 2 large pepperoni, bacon
Added line 1: 2 x Large, bacon, pepperoni.

  Subtotal     $28.56
  Discount      $0.00
  Tax           $1.86
  Tip           $0.00
  Total        $30.42

pizza> promo ILOVEPIZZA
ILOVEPIZZA added.

  Subtotal     $28.56
  Discount     -$2.86  (ILOVEPIZZA)
  Tax           $1.67
  Tip           $0.00
  Total        $27.37

pizza> tip 15%
Tip set to 15.00% of the bill after discount and tax.

  Subtotal     $28.56
  Discount     -$2.86  (ILOVEPIZZA)
  Tax           $1.67
  Tip           $4.11
  Total        $31.48

pizza> submit
Submitted. Order a60a4027a5ce4bdfa49cf0eae481cfee is NotStarted (version 1).
Service total: $31.48

  Subtotal     $28.56
  Discount     -$2.86  (ILOVEPIZZA)
  Tax           $1.67
  Tip           $4.11
  Total        $31.48
```

| Command | Example | What it does |
| --- | --- | --- |
| `add <qty> <size> [topping, ...]` | `add 2 large pepperoni, extra cheese` | Adds a line. Toppings are comma-separated because some names have spaces. |
| `remove <line>` | `remove 1` | Removes a line |
| `modify <line> <qty> <size> [topping, ...]` | `modify 1 1 medium bacon` | Replaces a line |
| `modify <line> +<topping> -<topping> ...` | `modify 1 +chicken -bacon` | Adds or removes toppings on a line and keeps its size and quantity. Put the name right after `+` or `-`; names with spaces need no quotes: `modify 1 +extra cheese`. |
| `tip <dollars>` or `tip <percent>%` | `tip 5.00`, `tip 15%` | Sets the tip |
| `promo <code>` or `promo remove <code>` | `promo ILOVEPIZZA` | Adds or removes a promo code. `promo` on its own lists the codes. |
| `menu` | `menu` | Shows each size with its base price and topping price per category, the toppings in each category, and the promo codes with their discount, condition and conflicts. Built from the menu data, so a new size, topping or promo appears without a code change. |
| `describe` | `describe` | Shows each line and the total |
| `submit` | `submit` | Sends the order to the service |
| `status` | `status` | Gets the submitted order's status and version |
| `update` | `update` | Replaces the submitted order with the current draft |
| `cancel` | `cancel` | Cancels the submitted order |
| `help`, `quit` | | |

### Run in Docker

To run the service in a container instead of with `dotnet run`, run:

```
docker compose up --build -d
```

`-d` runs the container in the background. To see its log, run `docker compose logs order-service`, or open the container in Docker Desktop.

The image builds in two stages: the .NET 10 SDK image publishes the service, and the smaller ASP.NET runtime image runs it as a non-root user. The container listens on port 8080, which Compose maps to `http://localhost:5203`, the same address as `dotnet run`. Then run the builder in either of two ways:

| Builder runs | Command |
| --- | --- |
| In a container (Docker only) | `docker compose run --rm -it builder`, described in [Run the builder and the tests in Docker](#run-the-builder-and-the-tests-in-docker) |
| On your machine (needs the .NET SDK) | `dotnet run --project src/Pizza.Builder`, with no extra settings, because the service is on `http://localhost:5203` |

The database is `/data/orders.db` on the named volume `orders-data`, so orders survive `docker compose down` and rebuilds. To start over with an empty database, remove the volume:

```
docker compose down -v
```

Port 5203 can be used by only one service at a time: stop a `dotnet run` service before starting the container, or the other way around.

#### Run the builder and the tests in Docker

The builder and the tests also have Compose services. They are in the `tools` profile, so `docker compose up` doesn't start them; `docker compose run` starts them on demand.

To run the builder in a container, against the service container:

```
docker compose run --rm -it builder
```

| Part | Meaning |
|---|---|
| `--rm` | Removes the builder container when you quit |
| `-it` | Connects your terminal, so you can type commands |
| `builder` | Talks to `http://order-service:8080` over the Compose network, and starts the service container if it isn't running |

To run the tests in a container:

```
docker compose run --rm tests
```

Arguments after `tests` go to `dotnet test`, for example `docker compose run --rm tests --filter "FullyQualifiedName~Kitchen"`. The service tests host the API in-process with their own SQLite file, so they don't need the service container.

`run` doesn't rebuild an existing image. After you change code, add `--build`, for example `docker compose run --rm --build tests`.

### Run the tests

```
dotnet test
```

```
Passed!  - Failed:     0, Passed:   172, Skipped:     0, Total:   172, Duration: 4 s - Pizza.Tests.dll (net10.0)
```

The service tests start the real service in memory against a fresh SQLite file in the temp folder, so they exercise the real SQL. To run one test, such as the cancel-versus-kitchen race:

```
dotnet test --filter "FullyQualifiedName~CancelVersusKitchenStart"
```

## Service API

| Method | Route | Behavior |
| --- | --- | --- |
| POST | `/orders` | Submit. Requires an `Idempotency-Key` header. The service generates the order ID and returns 201 with ID, status, total and version. A retry with the same key and the same order returns 200 with the existing order. The same key with a different order is a 422. See [Idempotency key](#idempotency-key). |
| GET | `/orders/{id}` | Status, contents, total and version. The response also sends the version in the `ETag` header; send it back in `If-Match` on `PUT`. |
| PUT | `/orders/{id}` | Full replacement. Requires `If-Match` with the version. Allowed only while Not Started, otherwise 409 with the current status. A stale version is a 409 with the current version. |
| DELETE | `/orders/{id}` | Cancel. Allowed only while Not Started, otherwise 409 with the current status. Sets the terminal status Cancelled and keeps the row. |
| POST | `/kitchen/orders/{id}/advance` | Simulated kitchen. Moves the order one step: Not Started, Started, Ready for Pickup, Delivered. A Cancelled or Delivered order is skipped with a 409. |

Statuses in JSON: `NotStarted`, `Started`, `ReadyForPickup`, `Delivered`, `Cancelled`.

Money in responses is integer cents (`totalCents`), plus a formatted `total`. The service prices every order itself and ignores any total a client sends.

### Idempotency key

The `Idempotency-Key` header lets a client resend a submit after a timeout without placing a second order.

| Step | What happens |
| --- | --- |
| The client creates the key | Once per submission, not once per request. The builder uses `Guid.NewGuid()` and sends the same key on every retry of that submission. Any string of up to 200 characters works. |
| The service stores it | In the `idempotency_key` column on the order row itself, with a UNIQUE index. There's no separate key table. |
| The service inserts first | One statement, `INSERT ... ON CONFLICT(idempotency_key) DO NOTHING RETURNING ...`, either creates the row or does nothing. Only when it does nothing does the service read the row that holds the key. It never reads first and then inserts, so two concurrent retries can't both create an order: the UNIQUE index decides. |
| The service compares the order | It stores a SHA-256 hash of the order in canonical form: menu spelling for sizes and toppings, toppings sorted, promo codes normalized, de-duplicated and sorted. Requests that differ only in case, topping order or JSON formatting count as the same order. |

| Request | Response |
| --- | --- |
| New key | `201 Created` with the new order |
| Same key, same order | `200 OK` with the existing order: same ID, no second order |
| Same key, different order | `422 Unprocessable Entity`: a key can't be reused for another order |
| No key, or a key over 200 characters | `400 Bad Request` |

The key applies only to `POST /orders`. `GET`, `PUT` and `DELETE` find the order by the ID in the URL, and `PUT` guards against stale changes with the `If-Match` version instead of the key. An invalid order is refused with a 422 before the key is looked at, so it never uses up a key.

### Request body

```json
{
  "lines": [{ "size": "Large", "quantity": 2, "toppings": ["pepperoni", "bacon"] }],
  "promoCodes": ["ILOVEPIZZA"],
  "tip": { "percent": 15 }
}
```

`tip` is `{"dollars": 4.50}` or `{"percent": 15}`, as a JSON number or a string, and is optional ($0 if left out). `promoCodes` is optional. Sizes, toppings and codes are case-insensitive.

### Examples

The examples use `curl` in bash: Git Bash on Windows, or a macOS or Linux shell. They were run in this order against a running service. Each response shows the status line, the `Location` and `ETag` headers when present, and the JSON body. The service returns compact JSON; it's formatted here for reading, and some repeated bodies are shortened with `...`.

Set up the shared values:

```bash
BASE=http://localhost:5203
KEY="readme-$(date +%s)"
ORDER='{"lines":[{"size":"Large","quantity":2,"toppings":["pepperoni","bacon"]}],"promoCodes":["ILOVEPIZZA"],"tip":{"percent":15}}'
```

#### Submit an order

```bash
curl -s -i -X POST $BASE/orders -H "Content-Type: application/json" -H "Idempotency-Key: $KEY" -d "$ORDER"
```

```
HTTP/1.1 201 Created
ETag: "1"
Location: /orders/c348a2defd4a424f8262743fc72163ad
```

```json
{
  "id": "c348a2defd4a424f8262743fc72163ad",
  "status": "NotStarted",
  "version": 1,
  "lines": [
    { "size": "Large", "quantity": 2, "toppings": ["bacon", "pepperoni"] }
  ],
  "promoCodes": ["ILOVEPIZZA"],
  "tip": { "percent": "15.00" },
  "price": {
    "subtotalCents": 2856,
    "discountCents": 286,
    "taxCents": 167,
    "tipCents": 411,
    "totalCents": 3148,
    "total": "$31.48",
    "appliedPromos": ["ILOVEPIZZA"],
    "messages": []
  }
}
```

Keep the ID for the later examples:

```bash
ID=c348a2defd4a424f8262743fc72163ad   # the id from your own response
```

#### Retry with the same key

Run the same submit command again. The service returns the existing order instead of creating a second one:

```
HTTP/1.1 200 OK
ETag: "1"
```

```json
{ "id": "c348a2defd4a424f8262743fc72163ad", "status": "NotStarted", "version": 1, ... }
```

#### Same key, different order

```bash
curl -s -i -X POST $BASE/orders -H "Content-Type: application/json" -H "Idempotency-Key: $KEY" \
  -d '{"lines":[{"size":"Small","quantity":1}]}'
```

```
HTTP/1.1 422 Unprocessable Entity
```

```json
{
  "message": "This Idempotency-Key was already used for a different order. Use a new key for a new order."
}
```

#### Missing idempotency key

```bash
curl -s -i -X POST $BASE/orders -H "Content-Type: application/json" -d "$ORDER"
```

```
HTTP/1.1 400 Bad Request
```

```json
{
  "message": "The Idempotency-Key header is required: one value per order, reused on every retry (at most 200 characters)."
}
```

#### Conflicting promo codes

```bash
curl -s -i -X POST $BASE/orders -H "Content-Type: application/json" -H "Idempotency-Key: $KEY-promos" \
  -d '{"lines":[{"size":"Large","quantity":2}],"promoCodes":["ILOVEPIZZA","SAVE5"]}'
```

```
HTTP/1.1 422 Unprocessable Entity
```

```json
{
  "message": "The order is not valid.",
  "errors": ["SAVE5 can't be combined with ILOVEPIZZA. Remove ILOVEPIZZA first."]
}
```

#### Get an order

```bash
curl -s -i $BASE/orders/$ID
```

```
HTTP/1.1 200 OK
ETag: "1"
```

The body is the same as the submit response.

#### Update an order

Replace the order with `SAVE5` and no tip, at version 1:

```bash
curl -s -i -X PUT $BASE/orders/$ID -H "Content-Type: application/json" -H 'If-Match: "1"' \
  -d '{"lines":[{"size":"Large","quantity":2,"toppings":["pepperoni","bacon"]}],"promoCodes":["SAVE5"]}'
```

```
HTTP/1.1 200 OK
ETag: "2"
```

```json
{
  "id": "c348a2defd4a424f8262743fc72163ad",
  "status": "NotStarted",
  "version": 2,
  "lines": [
    { "size": "Large", "quantity": 2, "toppings": ["bacon", "pepperoni"] }
  ],
  "promoCodes": ["SAVE5"],
  "tip": { "dollars": "0.00" },
  "price": {
    "subtotalCents": 2856,
    "discountCents": 500,
    "taxCents": 153,
    "tipCents": 0,
    "totalCents": 2509,
    "total": "$25.09",
    "appliedPromos": ["SAVE5"],
    "messages": []
  }
}
```

#### Update with a stale version

Send a different change, still at version 1:

```bash
curl -s -i -X PUT $BASE/orders/$ID -H "Content-Type: application/json" -H 'If-Match: "1"' \
  -d '{"lines":[{"size":"Small","quantity":1}]}'
```

```
HTTP/1.1 409 Conflict
```

```json
{
  "message": "The order changed since you read it. It is now at version 2. Get it again and resend your change.",
  "currentStatus": "NotStarted",
  "currentVersion": 2
}
```

#### Update without If-Match

```bash
curl -s -i -X PUT $BASE/orders/$ID -H "Content-Type: application/json" \
  -d '{"lines":[{"size":"Small","quantity":1}]}'
```

```
HTTP/1.1 428 Precondition Required
```

```json
{
  "message": "The If-Match header is required: send the version from your last read of the order."
}
```

#### The kitchen starts the order

```bash
curl -s -i -X POST $BASE/kitchen/orders/$ID/advance
```

```
HTTP/1.1 200 OK
ETag: "3"
```

```json
{ "id": "c348a2defd4a424f8262743fc72163ad", "status": "Started", "version": 3, ... }
```

#### Cancel after the kitchen started

```bash
curl -s -i -X DELETE $BASE/orders/$ID
```

```
HTTP/1.1 409 Conflict
```

```json
{
  "message": "The order can't be cancelled because it is Started.",
  "currentStatus": "Started",
  "currentVersion": 3
}
```

#### Cancel while Not Started, then the kitchen skips it

Submit a second order with a new key, and cancel it before the kitchen starts it:

```bash
ID2=$(curl -s -X POST $BASE/orders -H "Content-Type: application/json" -H "Idempotency-Key: $KEY-2" -d "$ORDER" | sed -n 's/.*"id":"\([0-9a-f]*\)".*/\1/p')
curl -s -i -X DELETE $BASE/orders/$ID2
```

```
HTTP/1.1 200 OK
ETag: "2"
```

```json
{ "id": "004671cea6054dee81a36e25f45f7531", "status": "Cancelled", "version": 2, ... }
```

```bash
curl -s -i -X POST $BASE/kitchen/orders/$ID2/advance
```

```
HTTP/1.1 409 Conflict
```

```json
{
  "message": "The order was cancelled, so the kitchen skipped it.",
  "currentStatus": "Cancelled",
  "currentVersion": 2
}
```

#### Unknown order

```bash
curl -s -i $BASE/orders/no-such-order
```

```
HTTP/1.1 404 Not Found
```

```json
{
  "message": "No order with ID 'no-such-order'."
}
```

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
| Rates | Stored as integer basis points (8% = 800, 6.5% = 650), so every rate calculation is integer arithmetic. One helper, `Money.ApplyRate`, does the half-up rounding. |
| Topping prices | Derived from the base price per size, never stored as constants. Basic: $0.40, $0.56, $0.96. Premium: $0.55, $0.77, $1.32. Every one is whole cents. |
| Topping price for a future rate | If a new category rate gave a fraction of a cent, the topping price rounds half-up like every other fraction. The current menu never hits this. |
| Order of calculation | Subtotal, then promo discount, then tax on the discounted amount, then tip. |
| Tax base | The subtotal after discount. The tip is not taxed. |
| Percentage tip base | Percent of the bill after discount and tax. The two alternatives are in the next table. |
| Price authority | One shared pricing library. The service recomputes on submit and update and ignores any client total. |
| What the customer sees | The final total, with discount, tax and tip included, shown as a breakdown (subtotal, discount, tax, tip, total). Tip defaults to $0 and promo to none until set. |
| Menu | Lives in the shared pricing library as data. No menu endpoint (cut list). |
| Order description | Generated on request from the order's current state, never stored. Each line shows quantity, size and toppings (sorted alphabetically) and its own line total, then the order breakdown and total. |

The spec says a tip can be "a percentage of the total bill" without saying which total. For golden case 4 (subtotal $28.56, discount $2.86, tax $1.67), a 15% tip comes out as:

| Tip base | Base amount | 15% tip |
| --- | --- | --- |
| After discount and tax (chosen) | $27.37 | $4.11 |
| After discount, before tax | $25.70 | $3.86 |
| Before discount and tax | $28.56 | $4.28 |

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
| What a promo rule sees | The subtotal before discount and the whole order. A new condition, such as a minimum pizza count, is a new rule class plus data, with no calculator change (covered by a test). |
| SAVE5 threshold | Strictly over $20.00. Exactly $20.00 does not qualify. Tested on the subtotal before any discount. |
| Conflicts | Checked when a code is entered, by presence, whether or not the discount would apply. Either side declaring the conflict is enough. |
| Conflict message | For example "SAVE5 can't be combined with ILOVEPIZZA. Remove ILOVEPIZZA first." |
| Eligibility | Checked on every recalculation. An ineligible code stays on the order and gives a $0 discount plus a message, for example "SAVE5 needs an order over $20.00." |
| Submitting with an ineligible code | Allowed. The order is accepted with no discount, and the customer sees the true total. |
| Unknown code | Refused with a clear message. |
| Same code twice | No-op. |
| Code format | Case-insensitive, with surrounding whitespace trimmed. |
| Server-side enforcement | The service re-validates conflicts and eligibility on every submit and update. Conflicting codes get a 422 with the same message. |
| Fixed-amount discount on a small order | Never more than the subtotal, so the total cannot go negative. |
| More than one eligible promo | Not possible with today's two codes, which conflict. If a future pair does not conflict, their discounts add up, capped at the subtotal. |
| Expiry dates, Exclusive flag | Not built. Extension points (see the cut list). |

### Service and retries

| Topic | Decision |
| --- | --- |
| Storage | Orders are rows in SQLite with a status column and a version, not messages in a queue. |
| Database location | `%LOCALAPPDATA%\PizzaOrderService\orders.db` by default, outside the repo. Override with `Database:Path`. `*.db`, `*.db-wal` and `*.db-shm` are git-ignored as a backstop. Tests use a fresh file in the temp folder. |
| SQLite settings | WAL journal mode and a 5-second `busy_timeout` on every connection, so a second writer waits instead of failing. |
| One statement per state change | Insert, update, cancel and kitchen advance are each a single SQL statement using `RETURNING`. A returned row means the change won. When nothing returns, a follow-up read only explains the 404 or 409; it never decides. |
| Idempotency key | The client creates one key per submission and reuses it on every retry. It travels in an `Idempotency-Key` header and is required on submit. It is a column on the order row with a UNIQUE index. |
| Replay, same key and payload | Returns the existing order (same order ID) with 200. |
| "Same payload" for a retry | Compared in canonical form: menu spelling, toppings sorted, promo codes normalized and de-duplicated. So `" ilovepizza"` and `"ILOVEPIZZA"` are the same payload. The hash of the original submission is stored separately from the current contents, so a replay after a PUT still matches. |
| Replay after an update | Returns 200 with the order's current state, not the original submission. |
| Same key, different payload | Rejected with a 422 and a clear message. |
| Concurrent duplicates | Handled by the unique constraint (insert, and on conflict fetch the existing row), not by check-then-insert. |
| Cancel versus kitchen start | Both are a single conditional UPDATE, WHERE the status is still Not Started. The row that comes back (or not) says who won. |
| Update versus kitchen start | The same conditional update, also requiring the version the customer last saw. |
| Guarantee | Whatever the customer is told is true. If a cancel is confirmed, the kitchen never starts that order. If a cancel is refused, the order has started. |
| If-Match format | The version, quoted (`"3"`, as in the ETag) or bare (`3`). Missing is 428 Precondition Required. Not a number is 400. |
| PUT refused | Not Started is checked first: any other status is 409 with that status. A stale version on a Not Started order is 409 with the current version. |
| Retried PUT | If the conditional update loses but the stored order already equals the request (canonical form), the PUT returns 200 with the current order, whatever its status, so a retry after a lost response is not a false 409. A Cancelled order returns 409 even when the contents match, so the customer hears it was cancelled. Different contents still get 409. |
| Retried cancel | Cancelling an order that is already Cancelled returns 200 with the order again. |
| Kitchen skip | Advancing a Cancelled order, or one already Delivered, changes nothing and returns 409 with the current status. Every state change, including the kitchen's, bumps the version. |
| Tip in the API | `{"dollars": 4.50}` or `{"percent": 15}`, as a JSON number or a string. A number's exact source text is parsed, never converted to a double. |
| Quantity in the API | A JSON whole number. `1.5` or `"2"` is a 422 with the same message the builder shows. |
| Error bodies | `{"message": ..., "errors": [...], "currentStatus": ..., "currentVersion": ...}`, with the fields that apply. |

### Builder

| Topic | Decision |
| --- | --- |
| Edits | A change is applied only if the resulting order passes `OrderRules`; otherwise the draft stays as it was and the rule's message is shown. The breakdown is recalculated after every command. |
| Removing the last pizza with a tip set | The tip resets to $0 with a message, since a tip on an empty order is not allowed. |
| Service settings | `--service-url` or `PIZZA_SERVICE_URL` (default `http://localhost:5203`), `--timeout-seconds` or `PIZZA_TIMEOUT_SECONDS` (default 10). |
| Retries | A request with no response (timeout or connection failure) is retried up to 4 attempts, 0.5 s then doubling, with the same key and body. Any HTTP response ends the retries. |
| Key lifetime | One key per submission, made when submit starts, kept with a snapshot of the order sent until a 2xx or 4xx. After no answer or a 5xx (which does not say whether the order was saved), the next submit resends the same snapshot with the same key; edits made meanwhile are not included and the builder says so. |
| After submit | Shows the service total and flags any mismatch with the local total; the service total is what is charged. Submit again is refused until the order is cancelled; after a cancel, submit starts a new submission with a new key. |
| Update wording | The service answers 200 when the order already matches the draft. The builder says "Updated" only when the response is Not Started at the next version; otherwise it says nothing changed and shows the status. |

## Tests

172 tests in `tests/Pizza.Tests`: 71 for pricing, 47 for the service and 54 for the builder.

### Golden cases and edges

| What | Where |
| --- | --- |
| The five worked examples, to the cent on subtotal, discount, tax, tip and total | `Pricing/GoldenCaseTests` |
| Half-cent rounding in discount, tax and percentage tip, through the calculator | `Pricing/RoundingTests` |
| SAVE5 at exactly $20.00 (no discount) and $20.01 (discount), using real menu orders | `Pricing/PromoTests` |
| Both promos together refused in either order | `Pricing/PromoTests` |
| A $0 tip in dollars and in percent, and every tip rejection message | `Pricing/TipTests` |

### Invariants

| # | Invariant | Tests | Why this test |
| --- | --- | --- | --- |
| 1 | The builder's total equals the service's total | `Service/SubmitTests.RandomOrders_ServiceTotal_EqualsSharedCalculatorTotal` (100 seeded random orders through HTTP), `Builder/BuilderAgainstServiceTests`, `Builder/BuilderLifecycleTests.FullLifecycle_AgainstTheRealService` | It is the promise to the customer, and a few hand-picked orders can't cover the combinations of sizes, toppings, promos and tips. Random orders compare every component of the breakdown, not only the total. |
| 2 | The total is never negative and always whole cents | `Pricing/PricingInvariantTests` (5,000 seeded random orders), `Pricing/PromoTests.AmountOff_NeverExceedsSubtotal` | Whole cents hold by construction: every amount is a `long` of cents. The test checks what the type can't: never negative, a discount never above the subtotal, and the parts add up to the total. |
| 3 | The same idempotency key and payload yield one order, including concurrent submits | `Service/SubmitTests` (retry, equivalent payload, different payload, 25 concurrent submits with one key), `Builder/BuilderSubmitTests`, `Builder/BuilderAgainstServiceTests` | A retry after a timeout is the most likely way to place two orders. The concurrent test fails if the code checks before inserting instead of relying on the UNIQUE index. The lost-response test runs the builder against the real service with the first response dropped after the service saved the order. |
| 4 | Cancel versus kitchen start: exactly one wins | `Service/KitchenTests.CancelVersusKitchenStart_ExactlyOneWins_AndWhatTheCustomerIsToldIsTrue` (200 races, 400 requests released at once), `Service/KitchenTests.UpdateVersusKitchenStart_ExactlyOneWins` | It is the guarantee customers rely on. The test checks the final status against what each caller was told, not only who won. It logs the split, which came out about 2 to 1, so both sides really do win some races. |
| 5 | Update and cancel are refused after Started | `Service/KitchenTests.UpdateAndCancel_AfterStarted_Are409_WithTheCurrentStatus` (Started, Ready for Pickup, Delivered) | It uses the current version, so the only reason left to refuse is the status. |
| 6 | Conflicting promos are refused client-side and server-side | `Pricing/PromoTests`, `Builder/BuilderCommandTests.ConflictingPromo_IsRefused_UntilTheOtherIsRemoved`, `Service/SubmitTests.ConflictingPromos_Are422`, `Service/UpdateAndCancelTests.Update_WithConflictingPromos_Is422` | The service can't trust the client, so both sides check, in either order of entry. |
| 7 | Adding a menu item or promo needs no calculator change | `Pricing/ExtensibilityTests` | Adds a size, a topping category, a topping and a promo with a new kind of condition, all defined in the test project. If any of them needed a calculator change, this test could not compile or pass. |

### Evidence the tests can fail

Each check broke the code on purpose, ran the tests, and restored the code.

| Change | Result | Run by |
| --- | --- | --- |
| `Money.ApplyRate` truncates instead of rounding half-up | 11 of 66 pricing tests failed | Paul |
| `Money.ApplyRate` rounds an exact half down (`>=` to `>`) | 7 failed, all in `RoundingTests`. No golden case caught it. | Paul |
| Cancel without `AND status = 'NotStarted'` | The cancel-race test failed | Paul |
| Cancel as read-then-write in C# | The cancel-race test failed 3 runs out of 3, with both cancel and kitchen told they won | Claude Code |
| Insert without `ON CONFLICT DO NOTHING` | 4 idempotency tests failed | Claude Code |
| SAVE5 uses `>=` instead of `>` | The $20.00 boundary test failed | Claude Code |
| Builder makes a new key on every attempt | 5 builder tests failed, including the real-service lost-response test | Claude Code |
| Builder forgets the key after no answer | 2 builder tests failed | Claude Code |
| PUT retry: no 200 branch, or no Cancelled exception | 3 tests failed, then 1 | Claude Code |

### Not covered

| Gap | Why it matters |
| --- | --- |
| More than one service process against the same database | The races run inside one process on many SQLite connections. The SQL is the same with several processes, but no test runs that setup. |
| Real network timeouts | The tests simulate timeouts and lost responses inside the HTTP pipeline. No test runs against a slow or dropping network. |
| A crash between saving an order and responding | The lost-response test drops the response, not the process. |
| Load beyond the race tests | The largest test is 400 concurrent requests. There is no load or soak test. |
| The builder's prompt loop | `Program.cs` (reading lines, `help`, `quit`) has no automated test; it was checked by hand. The commands themselves are tested through `BuilderSession`. |
| The Docker setup | No automated test builds or runs the images. The service image was checked by hand: the five golden cases, a same-key retry, kitchen start and a refused cancel against the container, and an order surviving `docker compose down` and `up`. The builder and tests images were checked once: the tests container passed 153 of 153, and the builder container submitted the 2 Large ILOVEPIZZA 15% tip order and got $31.48 from the service container. |

## Design write-up

### The big idea: one total

The thing I cared about most is that the price you see while you're building the order is the price the restaurant charges. Not "close", the same. So there's one pricing function, in `Pizza.Pricing`, and both the builder and the service call it. The builder runs it after every command. The service runs it again on submit and ignores whatever total the client sends, so a client can't talk it into a different price.

### Money

Whole cents in a `long`, no doubles anywhere near money. The three places a fraction can show up (discount, tax, percentage tip) round half-up. It goes subtotal, discount, tax, then tip. Assumptions has the details, including why the tip comes after tax.

### Menu and promos are data

Sizes, toppings, topping categories and promos are all just data in the menu. Topping prices aren't stored, they're worked out from the size and the category's rate. A promo says what discount it gives, when it applies and which codes it can't be combined with, and the calculator doesn't know any promo by name. So a Party size, a Gourmet category or a new promo is a data change, and there are tests that do exactly that. Expiry dates or an "exclusive" flag would slot in the same way.

### Order lifecycle: tell the customer the truth

The orders sit in SQLite as rows with a status and a version. No queue, no background jobs. The main rule is that whatever the service tells the customer has to be true.

**Retrying after a timeout.** Say you're on a bad mobile connection and you hit submit:

1. The builder makes one idempotency key for this order and sends it along.
2. The service saves the order, but the response gets lost. To you it's just a timeout.
3. The builder retries with the same key and order. The unique index on the key says "already have that one", so the service hands back the saved order: same ID, one order, not two.
4. If every retry times out, the builder keeps the key, and your next `submit` reuses it.

**Cancelling right as the kitchen starts.** You hit cancel at the same moment the kitchen picks up your order:

1. Each request is a single SQL `UPDATE ... WHERE status = 'NotStarted'`. Nobody reads the status first and then writes.
2. The database runs them one after the other. The first changes the row; the second finds it's not Not Started anymore and changes nothing.
3. If the cancel went first, you're told it's cancelled and the kitchen skips it. If the kitchen went first, you get a 409 saying it's started.

Either way, what you're told is true: a confirmed cancel means the kitchen never starts it, and a refused cancel means it already had.

**Updates** work the same way, plus a version number. You can only update the version you last saw, which stops two people quietly overwriting each other.

Because the checks live in the SQL and not in a C# lock, they'd still hold with more than one copy of the service running, as long as they share one database.

### What I left out, and why

I kept it small on purpose: get pricing and the lifecycle right rather than spread thin. There's no auth, no payments (you pay at pickup), no menu endpoint and no order search. Idempotency keys never expire, and everything assumes one database. The kitchen is faked too: it's an endpoint you call to move an order to the next status. The cut list below has the full list. If I kept going, I'd look at key expiry, a menu endpoint so clients don't need the library, and a real database if it ever needed to scale past one.

## AI usage note

I used Claude Code (Claude Opus 5.5) for most of the build: the code, the tests and a first draft of this README, including the design write-up and this note, all working from rules and decisions I wrote down first, and I stopped it after each step to check the results. One thing I had to correct: after step 2 it reported 65 pricing tests and 42 service tests, but I'd seen 66 pricing tests in step 1, so I asked, and `dotnet test --list-tests` showed 66 and 41. One thing I verified myself: I took `AND status = 'NotStarted'` out of the cancel's `WHERE` in `OrderStore.cs`, watched the cancel-versus-kitchen race test fail, then restored it and watched it pass. The full log of AI mistakes and fixes, plus my other hand checks (two rounding mutations, and manual runs against the service locally and in Docker), is in `docs/NOTES.md`.

## Cut list

| Cut | Why |
| --- | --- |
| Menu endpoint | The menu lives in the shared library. Not needed for the exercise. |
| Idempotency key expiry | Keys are kept for the life of the order. A real service expires them. |
| Single-database assumption | Atomic updates rely on one database. Multiple writable replicas would need another approach. |
| Promo expiry dates and Exclusive flag | Not in the spec. Extension points only. |
| Real payments, auth, kitchen integration | Excluded by the spec. |
| Order list and search | Only GET by ID. |
| Builder cannot reload an order | The builder only knows orders submitted in its own session; there is no command to load an order by ID. |
