# Request Guard

An ASP.NET Core middleware that scores every incoming HTTP request as normal or attack, using a
model trained with ML.NET. It comes with a demo page where you can score a request, see which
parameter caused the verdict, and send the request through the middleware to watch it pass or
get blocked.

![The demo page scoring an SQL injection attempt](docs/screenshot.png)

## Results

Measured on 3,834 distinct requests that were held back from training (2,391 attacks, 1,443
normal).

| Detector | Attacks caught (recall) | Normal requests wrongly flagged | Flags that were right (precision) | Accuracy |
|---|---|---|---|---|
| **Model plus rules (what the middleware runs)** | **96.5%** | **1.1%** | **99.3%** | **97.4%** |
| ML.NET model alone | 96.4% | 1.1% | 99.3% | 97.4% |
| Hand-written signature rules, no ML | 30.7% | 0.0% | 100.0% | 56.8% |
| Always answer "normal" | 0.0% | 0.0% | none flagged | 37.6% |

- ROC AUC of the model on the test set: 0.996.
- Scoring one request takes about 0.25 ms on an Apple M-series laptop, measured inside the server
  after warm-up.
- Training is seeded and gives the same numbers on every run.

The signature rules catch under a third of the attacks because two thirds of the attacks in this
dataset are not classic SQL injection or cross-site scripting. They are tampered requests: a
renamed parameter, an illegal character in a price, a value that is encoded twice. A rule list
cannot enumerate those; a model that has learned what the application's normal traffic looks
like can.

## How it works

```
request ──> RequestGuardMiddleware ──> your application
                 │
                 ├─ path + decoded query + decoded form body ──> text
                 ├─ ML.NET: character 1-4 grams + word tokens ──> logistic regression ──> score 0..1
                 ├─ signature rules (SQL injection, XSS, path traversal, command injection)
                 └─ attack if score >= threshold or a rule matches
                        Monitor mode: add X-RequestGuard-* response headers, let it through
                        Block mode:   answer 403
```

## Decisions worth explaining

**90% of the downloaded file is not used.** The source file has 625,904 rows merged from several
places. Nearly all rows labelled normal are plain English sentences and nearly all rows with
browser headers are labelled attack. A model trained on all of it scores about 99% by learning
"does this look like an HTTP request?" and would then flag every real visitor. Only the 61,065
rows of the CSIC 2010 shop have both labels in the same format, so only those are used.

**The split is by distinct request.** 61% of the rows are exact copies of another row. A random
row split would put the same request in training and test, and the test score would measure
memory. The data is reduced to 25,581 distinct requests, 27 that appear with both labels are
dropped, and each label is split 70/15/15. Training gets its copies back, because how often a
request occurs is real information.

**The HTTP method is not a feature.** Every PUT in the data is an attack. That is a fact about
how the data was recorded, not about PUT, and a model that learned it would block every REST
update.

**The threshold is a product decision, not 0.5.** It is chosen on validation data as the lowest
value that flags at most 1 normal request in 100, and it came out at 0.788. The test set is used
once, to report.

| Threshold | Attacks caught | Normal wrongly flagged |
|---|---|---|
| 0.50 | 97.6% | 2.2% |
| **0.788 (shipped)** | **96.4%** | **1.1%** |
| 0.90 | 95.3% | 0.2% |
| 0.99 | 83.3% | 0.1% |

**Two trainers were compared on validation data.** L-BFGS logistic regression reached a
validation AUC of 0.997 and SDCA logistic regression 0.913, so L-BFGS ships.

**If scoring fails, the request is let through** and the failure is logged without the request
content. A broken model must not take the site down. A deployment that prefers to fail closed
changes one catch block.

## Limits

- The model learned the normal traffic of one application. On another application it would flag
  almost everything, and has to be retrained on that application's traffic.
- The data is from 2010. Modern attack techniques are not in it.
- About 1 normal request in 100 is flagged. In block mode that is a real user turned away, so a
  real deployment would start in monitor mode.
- A request with one extra, harmless-looking parameter is usually not flagged.
- Only the path, the query string and URL-encoded form bodies are inspected (the first 8 KB of
  the body). JSON bodies, headers and cookies are not.
- This is a learning project. It is not a replacement for a web application firewall.

## Run it

Needs the .NET 10 SDK. The trained model is in the repository, so the app runs straight away:

```bash
dotnet run --project src/RequestGuard.Api
# open the http://localhost:... address it prints
```

Add `?example=attack-1` to the address to open the page with an example already scored.

To reproduce the model and run the tests, download the data first (162 MB, checked against a
pinned SHA-256):

```bash
dotnet run --project tools/PrepareData
dotnet run -c Release --project src/RequestGuard.Training   # about 1 minute
dotnet test -c Release                                      # 74 tests, about 3 minutes
```

With Docker:

```bash
docker build -t request-guard .
docker run -p 8080:8080 request-guard
```

## Use the middleware

```csharp
builder.Services.AddSingleton(new RequestGuardOptions { Mode = GuardMode.Monitor, PathPrefix = "/" });
builder.Services.AddSingleton<RequestScorer>();
builder.Services.AddPredictionEnginePool<ModelInput, ModelOutput>().FromFile("model/model.zip");

app.UseMiddleware<RequestGuardMiddleware>();
```

`PredictionEnginePool` is used because ML.NET's `PredictionEngine` is not thread-safe.

## API

| Endpoint | Purpose |
|---|---|
| `POST /api/score` | Score `{ path, query, body }`; returns the score, the verdict and each parameter's effect |
| `GET /api/model-info` | The full evaluation report (`metrics.json`) and the middleware mode |
| `GET /api/examples` | Held-out example requests for the demo page |
| `ANY /tienda1/**` | The demo shop behind the middleware |
| `GET /health` | Liveness and model version |

The API is rate limited per client, caps request bodies, sends a strict Content-Security-Policy,
and never stores, logs or echoes the request content it scores.

## Layout

| Path | Purpose |
|---|---|
| `src/RequestGuard.Core` | Data loading, split, features, rules, training, metrics |
| `src/RequestGuard.Training` | Console app that trains and writes the model and its report |
| `src/RequestGuard.Api` | The middleware, the API, the demo page and the trained model |
| `tools/PrepareData` | Downloads and prepares the dataset |
| `tests/RequestGuard.Tests` | Unit tests, API tests and the model quality gate |

## Data

Requests come from the CSIC 2010 HTTP dataset (Spanish National Research Council): 36,000 normal
and 25,065 anomalous requests to one shop application. They are taken from the
[web-attack-detection](https://huggingface.co/datasets/YangYang-Research/web-attack-detection)
file on Hugging Face, which its uploader publishes under the MIT licence. The dataset itself is
not stored in this repository. Sixteen short example requests from it are, for the demo page.

## Licence

MIT. See `LICENSE`.
