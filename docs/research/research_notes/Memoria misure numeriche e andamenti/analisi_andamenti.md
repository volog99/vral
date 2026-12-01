# Analysing personal and engineering metrics over time: comparison, slowdown detection, cause finding (state of the art 2025-2026)

Scope: methods for a single-user, local-only .NET 10 assistant on one Windows 11 PC that keeps every numeric value forever (gate durations, token/USD, RAM free, latencies, review rounds, error counts, agent task durations, PC metrics), each linked to its event and to the commit/model/version that produced it.

Source note: entries marked "(fetched 2026-10-31)" were read in this session. Entries marked "(reference URL, not fetched this session)" are canonical primary sources cited from prior knowledge; the report writer should treat their details as lower-confidence.

## 1. Sound comparison of noisy measurements (repeats, medians/percentiles, CIs, rank tests, effect size; how CI perf systems avoid false alarms)

### Takeaway
Production CI-performance systems avoid false alarms with two gates together: a statistical test (t-statistic, change-point significance) and a minimum practical magnitude (2% at Mozilla, about 5% at DataStax Hunter), plus enough history (12+ points behind, a few ahead). Plain Student's t on raw values is now known to be precision-heavy but recall-poor on real performance data, which is non-normal. A 2026 Mozilla study found offline change-point methods and ensembles beat it.

### Cited Findings
- **Mozilla Perfherder (current production baseline):** compares at least about 12 preceding revisions against the current revision plus up to 11 following ones. The T-value is the confidence score. An alert fires only if the t-test exceeds a fixed threshold AND a separate magnitude threshold is passed — [Mozilla perf dataset paper, arXiv 2503.16332](https://arxiv.org/pdf/2503.16332)
- The Perfherder method uses a T-value threshold of 7 and a 2% magnitude check, and it assumes normality and equal variance. The authors argue software performance data often violates these assumptions — [Exploring Statistical CPD Techniques at Mozilla, arXiv 2606.18377 (2026)](https://arxiv.org/html/2606.18377) (fetched 2026-10-31)
- Third-party summary of the Treeherder code gives these defaults: min back window 12, max back window 24, fore window 12, t-threshold 7, alert threshold per test. The fore-window value conflicts with the "current + up to 11" description above, so verify it in the code — [DeepWiki: Treeherder performance monitoring](https://deepwiki.com/mozilla/treeherder/7-performance-monitoring)
- The Perfherder artifact schema exposes per-suite alert threshold (% change), fore window, min/max back window (limit 255) and detection-technique settings. The example uses `p_value_threshold` 0.01 — [Searchfox performance-artifact-schema.json](https://searchfox.org/firefox-main/source/testing/performance/common/performance-artifact-schema.json)
- Mozilla sheriffing docs: small changes of about 2-3% sit at "our threshold of detection" for noisy metrics. Thresholds differ by harness (for example, AWSY memory alerts at 0.25%) — [Firefox Performance Sheriffing docs](https://Firefox-source-docs.mozilla.org/testing/perfdocs/perf-sheriffing.html)
- **Measured Perfherder error profile:** of 3,912 alert summaries, 12.5% were false, 6.8% contained manually created alerts (missed detections), and 31.2% were uncertain. The baseline method scores F1 70.6%, precision 99.2%, recall 57.7% against 174 series annotated by 11 Mozilla engineers — [arXiv 2606.18377](https://arxiv.org/html/2606.18377) (fetched)
- **Annotator agreement ceiling:** mean one-vs-rest F1 among human annotators was 0.76 (median 0.79), and about 22% of changes were not agreed. Even experts disagree on what counts as a "change" — [arXiv 2606.18377](https://arxiv.org/html/2606.18377)
- **Bencher (open-source continuous benchmarking) threshold tests:** `static`, `percentage` (vs historical mean), `z_score`, `t_test` (Student's t prediction interval), `log_normal` (data must be positive), `iqr` (IQR multiples from historical median) and `delta_iqr` (IQR scaled by average % change). History is limited by `--threshold-min-sample-size` (min 2 for variance tests), `--threshold-max-sample-size` and `--threshold-window` (seconds, for example 4 weeks = 2419200). An alert fires when a new metric crosses a boundary limit, and `--error-on-alert` fails the run — [Bencher thresholds docs](https://bencher.dev/docs/explanation/thresholds/) (fetched)
- **Hunter (DataStax) magnitude filter:** changes under about 5% are discarded as not actionable. The user p-value threshold is usually 0.05 — [Hunter paper, arXiv 2301.03034](https://ar5iv.labs.arxiv.org/html/2301.03034) (fetched)
- **Rank tests and small samples:** Hunter rejected Mann-Whitney U because it needs about 30 points, while Hunter has to work with 4-7 points per segment — [Hunter paper](https://ar5iv.labs.arxiv.org/html/2301.03034)
- **MongoDB noise levels:** worst-case run-to-run variation is usually under 10%, but some sensitive tests vary 20% or more. Noise splits into platform, software and workload-generator components. Canary workloads detect changes in the test system itself, and a run whose canary moved is treated as suspect and rerun — [MongoDB CPD paper, arXiv 2003.00584 (ICPE 2020)](https://arxiv.org/html/2003.00584) (fetched)
- **Hodges-Lehmann caveats:** the estimator does not work well with ties (it can return 0 for samples that differ), and its good properties need a continuous, symmetric difference distribution. Variants are outlier-robust but differ in small samples — [Adjusted Win Ratio paper, arXiv 1912.09204](https://arxiv.org/pdf/1912.09204); [Springer s00190-013-0651-2](https://link.springer.com/article/10.1007/s00190-013-0651-2)
- **.NET-native robust statistics:** Perfolizer is "a performance analysis toolkit" that grew out of BenchmarkDotNet, is MIT-licensed and on NuGet, and is moving its core statistical engine to a separate project, Pragmastat — [perfolizer GitHub](https://github.com/AndreyAkinshin/perfolizer) (fetched; the README did not list the individual estimators)
- **Harrell-Davis quantile estimator (Akinshin):** a weighted sum of all order statistics. It is more accurate for light-tailed distributions but not robust. The trimmed variant drops low-weight order statistics using the beta highest-density interval — [arXiv 2111.11776](https://arxiv.org/abs/2111.11776v4)

### Inferences
- For Ryzhuk: summarize each window with the median and p90 (Harrell-Davis or plain), and compare two windows with the ratio of medians plus a bootstrap CI or Hodges-Lehmann shift. Declare a regression only if BOTH the CI excludes 0 AND |shift| ≥ a per-metric practical threshold, defaulting to 5% for durations as at Hunter or 2% for very stable metrics as at Mozilla. Report the effect as a % change with its interval, not a p-value.
- Personal series are sparse. A gate may run a few times a day. Rank tests with n<~10 per side have little power, so use window sizes of about 12 (Mozilla) or about 30 points / one month of data (Hunter, section 2) before trusting a verdict, and say "not enough data" explicitly.
- Store a "canary" measurement next to each gate run, such as a fixed micro-benchmark or the time for a fixed `dotnet --info`. A canary shift flags machine-state noise, like RAM pressure or a Windows Update, rather than code changes. This is the MongoDB practice.
- Bencher's `iqr` / `delta_iqr` thresholds are simple and median-based, so they suit skewed latency data, and they port to C# in a few lines.

### Gaps
- I did not fetch a primary source for bootstrap CIs of medians in benchmarking (for example, Kalibera & Jones "Rigorous benchmarking in reasonable time", 2013). The method is standard, but it is uncited here.
- I found no 2025-2026 primary write-up of Chromium's current anomaly-detection statistics (chromeperf). Only the bisect docs were found (section 3).

## 2. Change-point and anomaly detection (E-Divisive, PELT, BOCPD, CUSUM/SPC, STL, robust z; sparse irregular series; .NET / Python libraries)

### Takeaway
For retrospective "when did it change?" questions on short, noisy, non-normal series, offline non-parametric change-point detection is the evidence-backed choice: E-Divisive means as in MongoDB and Hunter/Otava, or kernel CPD (KCPA). Ensembles of offline methods did best at Mozilla in 2026. Online detectors (BOCPD, CUSUM, EWMA) alert quickly but did clearly worse in that study, so keep them as cheap "something just moved" flags, not as the verdict.

### Cited Findings
- **MongoDB chose E-Divisive means** (Matteson & James 2014). Reasons: no distributional assumption beyond a finite mean, recursive application, no training data, and fit for retroactive analysis. They used minimum cluster size N=3, and series typically held 100-500 points. Change points are recomputed after every run, and earlier ones can move or vanish as data accumulates. The newest point is never flagged, so alerts arrive 3-6 days after a regression — [MongoDB CPD paper](https://arxiv.org/html/2003.00584) (fetched)
- **MongoDB outcome:** the old threshold system produced about 100 tickets per useful one (2,393 first-level and 160 second-level tickets, 24 useful). CPD found all Jira-tracked regressions. The native C implementation was about 6,100× faster than the naive one, and all change points recompute in under 10 s per CI task — [MongoDB CPD paper](https://arxiv.org/html/2003.00584)
- **E-Divisive failure modes (MongoDB):** it cannot flag the most recent run. It can miss two close changes, such as a regression quickly reverted. The mn/(m+n) coefficient biases points toward the centre of long clusters. Correlated noise from the cloud or code alignment is handled poorly — [MongoDB CPD paper](https://arxiv.org/html/2003.00584)
- **Hunter (DataStax, ICPE 2023) modifications:** the randomized permutation significance test is replaced by Student's t-test, which makes results deterministic (stddev of change-point count 0 vs 1.174 over 30 runs). The series is split into fixed-size, possibly overlapping windows. Splitting uses a looser threshold, then a bottom-up merge removes weak points, which recovers nearby changes. On synthetic data Hunter beat PELT and DYNP, for example scenario 7 F1 0.926 vs 0.250 (PELT) and 0.444 (DYNP) — [Hunter paper](https://ar5iv.labs.arxiv.org/html/2301.03034) (fetched); [abstract](https://arxiv.org/abs/2301.03034)
- **Hunter recommendations:** use at least about a month / about 30 points of data. Limit notifications to changes from the last 7 days and run full-history analysis manually. Stabilize the environment, which in one team took false positives to zero. Noisy hardware (median ±10%) produces false positives no detector fixes — [Hunter paper](https://ar5iv.labs.arxiv.org/html/2301.03034)
- **Apache Otava (incubating)** is Hunter donated to the ASF in 2024. It does "continuous performance regression detection powered by statistical change point analysis", reads CSV, PostgreSQL, BigQuery and Graphite, can annotate Grafana and post to Slack, and has a CLI to compare a feature branch to a main baseline — [otava.apache.org](https://otava.apache.org/) (fetched); [8 Years of Optimizing Apache Otava, arXiv 2505.06758](https://arxiv.org/abs/2505.06758)
- **Otava speed (2025):** cumulative optimizations give a 18,000×-300,000× speedup over Matteson & James. The seventh generation is incremental, for the common case where points are appended, which makes on-demand interactive computation feasible. The Nyrkiö web service computes change points synchronously while the user browses — [arXiv 2505.06758](https://arxiv.org/abs/2505.06758) (abstract fetched)
- **Mozilla 2026 benchmark of CPD methods** on 174 annotated real series, scored as F1 / precision / recall:
  - Perfherder t-test baseline: 70.6 / 99.2 / 57.7
  - MongoDB E-Divisive (default): 73.4 / 78.9 / 73.1
  - KCPA upper bound: 83.5 / 95.7 / 84.4
  - Best online method (BOCPD, tuned): 67.1 / 73.1 / 67.7
  - Best hybrid (Welch, tuned): 67.1 / 64.7 / 78.7
  - Offline ensemble with 3-vote consensus: 78.4 / 86.4 / 75.3, the best deployable result

  E-Divisive was the most robust single method, beating the baseline in both default and tuned settings. Online ensembles were poor (F1 49.1), and EWMA was erratic, either silent or flooding. Results are hyperparameter-sensitive. Methods compared: offline AMOC, BinSeg, CPNP, KCPA, E-Divisive, PELT, RFPOP, SegNeigh, WBS; online ADWIN, BOCPD, CUSUM, EWMA, Page-Hinkley, Shewhart, KSWIN, CVMWIN, SPRT; hybrid CVM, MWU, KS, Levene, Welch — [arXiv 2606.18377](https://arxiv.org/html/2606.18377) (fetched, first 100k chars)
- **PELT** (Killick, Fearnhead, Eckley 2012): exact penalized segmentation in expected linear time — [arXiv 1101.1438](https://arxiv.org/abs/1101.1438) (reference URL, not fetched this session). The Python `ruptures` implementation takes model "l1" / "l2" / "rbf", `min_size` and `jump`, with the penalty `pen>0` given at `predict()`. It "computes the segmentation which minimizes the constrained sum of approximation errors" — [ruptures Pelt reference](https://centre-borelli.github.io/ruptures-docs/code-reference/detection/pelt-reference); [ruptures source](https://ctruong.perso.math.cnrs.fr/ruptures-docs/build/html/_modules/ruptures/detection/pelt.html). The RBF cost is slow (about 7 s for n=1,500 with Dynp, per a third-party benchmark) — [ruptures-rs PyPI](https://pypi.org/project/ruptures-rs/0.1.0/)
- **Non-parametric PELT on quantiles (ED-PELT):** using only K quantiles approaches full NP-PELT accuracy, with suggested K = ⌈4 log n⌉ — [Haynes, Fearnhead, Eckley, arXiv 1602.01254](https://arxiv.org/pdf/1602.01254)
- **BOCPD** (Adams & MacKay 2007): online Bayesian run-length posterior — [arXiv 0710.3742](https://arxiv.org/abs/0710.3742) (reference URL, not fetched)
- **SPC / EWMA (NIST e-Handbook):** EWMA_t = λY_t + (1−λ)EWMA_{t−1}, with λ commonly 0.2-0.3 (λ=1 is a Shewhart chart). Limits are EWMA_0 ± k·s·sqrt(λ/(2−λ)), usually with k=3. The chart is "sensitive to a small or gradual drift", unlike Shewhart. It assumes independent, normal data and an in-control Phase 1 baseline — [NIST/SEMATECH e-Handbook 6.3.2.4 EWMA](https://www.itl.nist.gov/div898/handbook/pmc/section3/pmc324.htm) (fetched). CUSUM chart: [NIST 6.3.2.3](https://www.itl.nist.gov/div898/handbook/pmc/section3/pmc323.htm) (reference URL, not fetched)
- **.NET options (ML.NET `Microsoft.ML.TimeSeries` 4.0.2):**
  - `DetectIidChangePoint`: adaptive kernel density with martingale scores, for i.i.d. data
  - `DetectChangePointBySsa`: Singular Spectrum Analysis, with training/seasonality windows
  - `DetectEntireAnomalyBySrCnn` and `DetectAnomalyBySrCnn`: spectral-residual anomaly detection

  Some integer-parameter overloads are marked obsolete — [Microsoft Learn TimeSeriesCatalog](https://learn.microsoft.com/en-us/dotnet/api/microsoft.ml.timeseriescatalog); [apisof.net](https://apisof.net/catalog/19e1892a50426de61e2d7c3c46a0cf22)
- **STL** seasonal-trend decomposition (Cleveland et al. 1990), available in statsmodels — [statsmodels STL](https://www.statsmodels.org/stable/generated/statsmodels.tsa.seasonal.STL.html) (reference URL, not fetched)

### Inferences
- Recommended for Ryzhuk, in layers:
  1. **Per-event online flag (cheap, C#):** robust z-score = (x − rolling median) / (1.4826·MAD) over the last N≈20 events of the same metric+context, or a Bencher-style `iqr` test. Use it only as "unusual run" tagging, never as a verdict.
  2. **Retrospective verdict (scheduled or on question):** E-Divisive means with Hunter's t-test significance and windows, via Apache Otava in a small Python sidecar that reads CSV/PostgreSQL (or a C# port, since the algorithm is small), plus ED-PELT/PELT from `ruptures` as a second voter. Accept a change point only if ≥2 of 3 detectors agree (Mozilla ensemble finding) and the magnitude is ≥ the practical threshold.
  3. **Slow drift:** an EWMA chart (λ≈0.2) on the per-day median, for gradual creep such as the gate getting 1% slower per week, which change-point methods miss.
- Sparse, irregular series: run CPD on the event index (ordinal order), not on wall-clock time. MongoDB and Hunter both operate on the sequence of test runs. Use time only for display and for seasonality covariates.
- Seasonality on a personal PC, such as nightly Windows maintenance, morning cold caches or weekday load, is better handled by stratifying (compare same hour bucket / same "cold vs warm" state) than by STL. STL needs regular sampling, which these event series lack (inference).
- The MongoDB/Hunter limitation "cannot flag the newest point" means questions like "is today's gate slow?" need the per-event robust-z layer, while "what changed since Tuesday?" needs CPD.
- ML.NET's SSA and IID detectors are usable in-process but are online martingale detectors assuming i.i.d. or regular series. I found no evidence of them being evaluated on software-performance data, so they are lower priority than an E-Divisive port.

### Gaps
- I did not read sections 7-8 of the Mozilla 2026 paper (tuning recommendations, threats to validity), because the text was truncated at 100k chars.
- I found no maintained pure-.NET E-Divisive, PELT or BOCPD library. Perfolizer historically shipped EdPelt / RqqPelt detectors, but I could not confirm their current presence, since the repo is migrating to Pragmastat.
- Apache Otava's current release version and parameter defaults were not on the landing page.

## 3. Attributing a change to its cause (commits, model/config changes, automated bisect, confounders)

### Takeaway
Industrial practice maps a change point to the commit range between the last "before" and first "after" run. Humans or bots then bisect that range by re-running the benchmark on intermediate commits (Chromium Pinpoint, MongoDB "Build Baron" triage). Confounders are controlled with canary tests, environment stabilization and reruns, not with statistics alone.

### Cited Findings
- **MongoDB attribution:** tests do not run on every commit, so a change point is assigned to the range since the previous run. Change points are grouped by git hash in a triage view and carry a "hazard level" (log of mean-after/mean-before). A rotating Build Baron acknowledges a point (schedules builds to isolate the commit and opens a Jira ticket) or hides it as noise. In 3 months that was 12,321 change points, 178 hashes and 79 unique tickets — [MongoDB CPD paper](https://arxiv.org/html/2003.00584) (fetched)
- **Chromium Pinpoint** "bisects the root cause of performance regressions over a CL range", descending into third_party repos (v8, skia) because perf tests are too slow to run on every revision and dependencies land several changes at once. It is started from the Chrome Performance Dashboard with prefilled start/end commits, and results are posted to the bug — [Chromium docs/speed/bisects.md](https://chromium.googlesource.com/chromium/src/+/da170c2267b2201954efe1c8fa5d2d89ab09f7bf/docs/speed/bisects.md); triage guidance in [addressing_performance_regressions.md](https://chromium.googlesource.com/chromium/src/+show/refs/heads/main/docs/speed/addressing_performance_regressions.md)
- The newer Pinpoint is a Go service running bisections as durable workflows integrated with the issue tracker. This comes from auto-generated documentation, so treat it with caution — [Skia buildbot pinpoint docs](https://skia.googlesource.com/buildbot/+/main/pinpoint/docs/ai_generated_documentation.md)
- **Confounders / test-system changes:** MongoDB canary workloads detect platform changes, and a run whose canary moved is rerun. Sustained cloud-related shifts are hidden and ticketed separately — [MongoDB CPD paper](https://arxiv.org/html/2003.00584)
- **Misattribution risk:** aggressive triage, such as acknowledging all points on a commit, creates audit inconsistencies — [MongoDB CPD paper](https://arxiv.org/html/2003.00584)
- **LLM-side causes are infrastructure too:** Anthropic's September 2025 postmortem traced intermittent quality degradation to three infrastructure bugs: context-window routing (up to 16% of Sonnet 4 requests at the worst hour), TPU output corruption, and an approximate top-k XLA miscompilation. "The evaluations we ran simply didn't capture the degradation users were reporting." They "relied too heavily on noisy evaluations" and struggled to link reports to specific recent changes. Remedies: more sensitive evals, continuous evals on true production systems, and deployment checks for unexpected characters — [Anthropic engineering postmortem](https://www.anthropic.com/engineering/a-postmortem-of-three-recent-issues) (fetched)

### Inferences
- For Ryzhuk: every measurement already links to commit, model and version, so attribution can be largely automatic:
  1. For a confirmed change point at index i, list all "change events" between the timestamps of points i−1 and i: commits (`git log A..B`), model ID changes, config/settings diffs, .NET SDK/NuGet versions, Windows updates and driver changes.
  2. Rank candidates by covariate deltas, such as RAM-free median, concurrent process count, CPU temperature/power plan or test count. If the metric normalized by a covariate (for example, gate seconds per test) shows no change, report a confounder rather than a regression.
  3. Offer an automated metric bisect: `git bisect run` with a script that runs the gate N=5 times and exits 0/1 on Hodges-Lehmann shift ≥ threshold, or 125 to skip non-building commits. The repo already uses the exit-125 convention in its `gate-rosso` skill.
- Record the "context fingerprint" with each value: machine ID, power source, free RAM at start, number of concurrent agent tasks, and cold/warm build cache. This mirrors MongoDB's split of noise into platform, software and workload. Without it, "slower since Tuesday" questions cannot separate "the code got slower" from "the PC was busier".
- Intermittent, partial-traffic regressions like Anthropic's 16% routing bug show up as a widened p90/p99 or a bimodal distribution before the median moves, so track tail percentiles and a multimodality signal, not only medians.

### Gaps
- I found no published "automated bisect on a metric" for single-developer setups. The approach above is extrapolated from Pinpoint and git bisect.
- I found no primary source quantifying how often confounders, as opposed to code, cause CI perf alerts.

## 4. Fixed benchmark suites to measure an assistant's fluidity over time (golden tasks, agent benchmarks, LLM eval drift)

### Takeaway
A periodically run, frozen "golden task" suite is the only way to separate assistant or model drift from changes in workload mix. The 2025 Anthropic postmortem shows such evals must be sensitive (they must clearly separate working from broken), run on the real production path, and be repeated enough to beat their own noise.

### Cited Findings
- Anthropic's lessons are to build evaluations that "can more reliably differentiate between working and broken implementations" and to run quality evaluations "continuously on true production systems". Noisy evaluations masked the bugs — [Anthropic postmortem](https://www.anthropic.com/engineering/a-postmortem-of-three-recent-issues)
- Separately, a later Anthropic postmortem (April 2026) attributed a Claude Code quality drop to three product-layer changes and a caching bug. This is from secondary coverage, not fetched — [implicator.ai coverage](https://www.implicator.ai/anthropic-traces-claude-code-quality-drop-to-three-product-changes-resets-limits/)
- Canary workloads (a fixed, unchanging test) separate "the system under test changed" from "the measurement system changed" — [MongoDB CPD paper](https://arxiv.org/html/2003.00584)
- Measured LLM API behaviour drift: GPT-3.5/GPT-4 behaviour changed substantially between March and June 2023 on fixed tasks — [Chen, Zaharia, Zou, "How is ChatGPT's behavior changing over time?", arXiv 2307.09009](https://arxiv.org/abs/2307.09009) (reference URL, not fetched; older, 2023)

### Inferences
- Ryzhuk golden suite (proposal):
  1. 10-30 frozen tasks covering the main assistant flows. Each has a fixed input, a deterministic checker (exact or structured pass/fail, not LLM-judge where possible) and recorded latency, tokens and cost.
  2. Run it weekly and on every model, version or config change, with k≥3 repeats per task, because LLM outputs are stochastic.
  3. Pin everything pinnable (model ID, temperature, tool versions, data snapshot).
  4. Store the suite version and never edit a task in place. Add a new task ID, retire the old one, and keep both series.
  5. Treat pass rate as a binomial: compare with a Wilson or bootstrap CI, not raw %.
  6. Feed the suite's latency, tokens and pass rate into the same change-point pipeline (section 2) and the attribution flow (section 3).
- Include one pure-infrastructure canary in the suite: a fixed local computation timed on every run. It decomposes "assistant slower" into machine, model API and own code.
- Failure modes to guard against: contamination (tasks leaking into prompts or memories), silent provider-side model updates behind the same alias (store the provider-returned model/version string), a suite too easy to detect breakage (Anthropic's lesson: add hard tasks), and too few repeats.

### Gaps
- I did not fetch 2025-2026 primary sources on agent-benchmark stability (for example, SWE-bench Verified, Terminal-Bench or tau-bench variance studies, or HELM-style living benchmarks). Repeat-count guidance (k) is inference, not sourced.
- I found no source on golden-task suites specifically for single-user personal assistants.

## 5. Forecasting and "compare with future" (baselines, ETS/Prophet-like, conformal intervals, goal tracking)

### Takeaway
"Compare with future" is best implemented as: freeze a baseline distribution now, then forecast the expected range for future events with a simple model (ETS or a robust rolling baseline) wrapped in conformal prediction intervals. Future values are then judged as inside or outside a calibrated band, and goals are tracked as the probability of being below a target. Heavy models (Prophet, neural) are not needed at this data scale.

### Cited Findings
- **Nixtla statsforecast `AutoETS`:** `AutoETS(season_length=1, model='ZZZ', damped=None, phi=None, prediction_intervals=None)` produces native prediction intervals by default. A `ConformalIntervals(h, n_windows)` object adds distribution-free intervals for models without native ones. It requires n_windows ≥ 2 and n_windows·h < series length — [statsforecast conformal tutorial](https://nixtlaverse.nixtla.io/statsforecast/docs/tutorials/conformalprediction.html); [AutoETS docs](https://nixtlaverse.nixtla.io/statsforecast/docs/models/AutoETS); [uncertainty intervals tutorial](https://nixtlaverse.nixtla.io/statsforecast/docs/tutorials/uncertaintyintervals.html)
- A DuckDB community extension (`anofox_forecast`) offers in-database forecasting. It surfaced in search but I did not inspect it — [DuckDB community extensions: anofox_forecast](https://www.duckdb.org/community_extensions/extensions/anofox_forecast)
- **Baseline representativeness:** EWMA/SPC limits require an in-control Phase 1 baseline. If the history is not in control, Phase 1 work is needed first — [NIST e-Handbook EWMA](https://www.itl.nist.gov/div898/handbook/pmc/section3/pmc324.htm)
- **Bencher baseline windowing:** comparisons use a configurable rolling window (time or sample count), for example 4 weeks — [Bencher thresholds](https://bencher.dev/docs/explanation/thresholds/)
- **Otava** compares feature branches against a main-branch baseline — [otava.apache.org](https://otava.apache.org/)

### Inferences
- Recommendations:
  1. Named, immutable baselines ("gate@2026-10-31": the median/p90 with bootstrap CI over the last 30 runs, plus the commit/model/version set). Future questions like "is it faster than the October baseline?" become a two-sample comparison (section 1).
  2. Rolling expected band: split-conformal intervals over a robust baseline (rolling median plus empirical residual quantiles). This is about 30 lines of C# and needs no sidecar, with AutoETS plus ConformalIntervals in the Python sidecar for metrics with trend. Conformal coverage assumes exchangeability, so recalibrate after every confirmed change point.
  3. Goal tracking: express goals as "p50 gate < X min" and report P(next-week median < X) from the bootstrap or conformal band, plus the trend slope (Theil-Sen, robust) and an "ETA to goal at current slope".
- Prophet-like models are older for this use case. They need regular sampling and many points, and personal metric series are sparse and event-driven (inference, not sourced).

### Gaps
- I did not fetch a primary conformal-prediction-for-time-series reference (for example, EnbPI or adaptive conformal inference papers), or 2025-2026 benchmarks of light forecasting for sparse series.
- I found no source on goal-tracking methodology for personal metrics. Section 5's goal design is inference.
