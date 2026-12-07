# Request Guard

A malicious HTTP request detector for ASP.NET Core, built with ML.NET.

**Status: in progress.** Stage 1 of 8 (data checks). This README will be rewritten with measured
results when the model exists; it makes no accuracy claims yet.

## What it will be

A middleware that scores each incoming request as normal or attack with a model trained in
ML.NET, with a measured latency per request and a threshold chosen from the precision and recall
trade-off.

## Data

Requests come from the CSIC 2010 HTTP dataset (one shop application, 36,000 normal and 25,065
anomalous requests), taken from the
[web-attack-detection](https://huggingface.co/datasets/YangYang-Research/web-attack-detection)
file on Hugging Face, which its uploader publishes as MIT. That file merges several sources; only
the CSIC rows are used, for the reason given in `lessons/01-know-your-data.md`.

The data is not stored in this repository. `tools/PrepareData` downloads it and checks its
SHA-256 before use.

## Run

```bash
dotnet run --project tools/PrepareData
dotnet test
```

Needs the .NET 10 SDK.

## Layout

| Path | Purpose |
|---|---|
| `src/RequestGuard.Core` | Data loading and, stage by stage, the ML code |
| `tools/PrepareData` | Downloads and prepares the dataset |
| `tests/RequestGuard.Tests` | Tests for every stage |
| `lessons/`, `notes/` | The lesson for each stage and my answers |
