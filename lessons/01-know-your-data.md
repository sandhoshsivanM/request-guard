# Stage 1: Know your data

Most ML projects that fail do not fail at the model. They fail because nobody looked at the data
first. In this stage you train nothing. You answer four questions about the data in C#, and you
see one real example of a dataset that would have given you a false result.

## The goal of the whole project

An ASP.NET Core middleware that looks at each incoming HTTP request and says "normal" or
"attack". The model learns this from labelled examples of both.

## The data

The requests come from the **CSIC 2010 HTTP dataset**: traffic to one online shop application,
recorded by the Spanish National Research Council. Each request is labelled normal or anomalous
(SQL injection, cross-site scripting, file disclosure probes, tampered parameters and others).

One row, after preparation, has five fields:

| Field | Example | Note |
|---|---|---|
| `Method` | `POST` | GET, POST or PUT |
| `Path` | `/tienda1/publico/anadir.jsp` | "tienda" is Spanish for shop |
| `Query` | `id=2&nombre=Queso` | the part after `?`, still URL-encoded |
| `Body` | `id=3&nombre=Jam%F3n&precio=39` | the form data of a POST or PUT |
| `IsAttack` | `true` | the label |

The headers are left out on purpose. In this dataset they are identical on every row, and the
session cookie is a random id. A column that never changes teaches the model nothing, and a
random id invites it to memorise rows.

## A warning from the real file: why 90% of it is thrown away

The file we download has 625,904 rows and claims to be one dataset of "web attacks". I counted
what is in it before using it:

| What the row looks like | Labelled normal | Labelled attack |
|---|---|---|
| Plain English sentences (quiz questions, names) | 184,461 | 253 |
| A request with a full block of browser headers | 4 | 112,749 |
| A single payload string full of symbols | 72,323 | 139,649 |
| A short token | 38,341 | 17,059 |
| CSIC shop requests | 36,000 | 25,065 |

Look at the first two lines. Almost every English sentence is "normal" and almost every row with
browser headers is "attack". A model trained on the whole file would learn "does it look like an
HTTP request?", score about 99%, and block every real visitor, because every real visitor sends
browser headers.

This is called **shortcut learning**: the model finds an easy pattern that separates the labels in
the file but has nothing to do with the real task. The accuracy number looks excellent and means
nothing.

Only the CSIC rows have both labels in the same format from the same application. So those
61,065 rows are the dataset for this project. `tools/PrepareData` extracts them.

An interviewer who has done real ML will recognise this story at once. "I threw away 90% of the
data because the labels could be guessed from the format" is a stronger statement than any
accuracy number.

## Set up

```bash
dotnet run --project tools/PrepareData   # downloads 162 MB once, writes data/requests.csv
dotnet test --filter Dataset             # 3 tests, all should pass
```

## Your tasks

Open `src/RequestGuard.Core/Explore.cs`. Write the four methods. Each has a hint in its comment.

1. `AttackRate`: what share of the requests are attacks?
2. `AccuracyOfAlwaysNormal`: how accurate is a "model" that says "normal" every time?
3. `AttackRateByMethod`: the attack rate for GET, POST and PUT separately.
4. `DuplicateShare`: what share of rows is an exact copy of another row?

Check your work:

```bash
dotnet test --filter Stage1
```

There are 12 tests. They fail now and all pass when the four methods are right. The first 8 use
five hand-made rows, so you can work out the expected answer on paper. The last 4 use the real
data.

## Why each task matters

**Task 1 and 2, the baseline.** If 99% of requests were normal, a model that always says "normal"
would be 99% accurate and useless. Before you train, you need the score of the laziest possible
answer. Every result later in this project is reported next to that number.

**Task 3, a suspicious feature.** One of the three methods will give you a surprising rate. Ask
yourself whether a model that learns this is learning about attacks or about how this particular
dataset was recorded.

**Task 4, duplicates.** In stage 2 you will split the data into a part to train on and a part to
test on. Think now about what happens to the test score if the same request can sit in both parts.

## When you are done

Answer the questions in `notes/01-answers.md` in your own words. Short answers are fine. Then tell
me, and I will review the code and the answers before stage 2.

## The stages ahead

| Stage | What you build | What you learn |
|---|---|---|
| 1 | Data checks (this stage) | Baselines, shortcut learning, duplicates |
| 2 | Train and test split | Leakage, why a random split can lie |
| 3 | A rule-based detector with no ML | The baseline a real model must beat |
| 4 | The first ML.NET model | Text features, pipelines, training |
| 5 | Evaluation | Precision, recall, the confusion matrix, choosing a threshold |
| 6 | Improving the model | Feature choices, comparing trainers, cross-validation |
| 7 | ASP.NET Core middleware | `PredictionEnginePool`, latency per request, benchmarks |
| 8 | Hardening and README | Limits, failure behaviour, an honest write-up |
| Later | An AI agent that triages the flagged requests | Tool calling, on top of your own model |
