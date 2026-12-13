using System.Globalization;
using System.IO;
using System.Text.Json;
using OpenCvSharp;
using VisionInspection.Detection.Football;
using VisionInspection.Models;
using VisionInspection.Plugins;

namespace VisionInspection.Detection;

public sealed class FootballAnalysisNode : IModelNode, IPluginRuntime
{
    public static readonly IReadOnlyList<ParamDef> StaticParamDefs =
    [
        new() { Key = "source", Label = "多目标跟踪来源", Kind = "nodesource", Default = "" },
        new() { Key = "team_a", Label = "A队名称", Default = "A队" },
        new() { Key = "team_b", Label = "B队名称", Default = "B队" },
        new() { Key = "pitch_length", Label = "球场长度 m", Default = "105" },
        new() { Key = "pitch_width", Label = "球场宽度 m", Default = "68" },
        new() { Key = "a_direction", Label = "A队进攻方向", Kind = "choice", Default = "向右", Choices = ["向右", "向左"] },
        new() { Key = "play_state", Label = "比赛状态", Kind = "choice", Default = "比赛中", Choices = ["比赛中", "死球", "暂停"] },
        new() { Key = "possession_mode", Label = "球权计算方式", Kind = "choice", Default = "米制标定", Choices = ["米制标定", "画面近邻估计"] },
        new() { Key = "image_radius", Label = "画面控球半径/球员身高", Default = "0.8" },
        new() { Key = "image_ambiguity", Label = "画面双方距离余量/身高", Default = "0.2" },
        new() { Key = "min_possession_seconds", Label = "控球率最少有效时间 s", Default = "2" },
        new() { Key = "min_possession_coverage", Label = "控球率最少有效覆盖 %", Default = "30" },
        new() { Key = "referee_color", Label = "", Kind = "hidden", Default = "" },
        new() { Key = "possession_radius", Label = "控球关联半径 m", Default = "2" },
        new() { Key = "ambiguity", Label = "双方距离判定余量 m", Default = "0.5" },
        new() { Key = "confirm_seconds", Label = "球权稳定确认 s", Default = "0.3" },
        new() { Key = "max_gap", Label = "最大有效相邻帧间隔 s", Default = "0.5" },
        new() { Key = "unknown_timeout", Label = "未知球权结束回合 s", Default = "2" },
        new() { Key = "danger_depth", Label = "危险区域距底线深度 m", Default = "30" },
        new() { Key = "danger_width", Label = "危险区域居中宽度 m", Default = "44" },
        new() { Key = "ball_conf", Label = "足球最低置信度", Default = "0.25" },
        new() { Key = "color_distance", Label = "球衣Lab最大色差", Default = "65" },
        new() { Key = "color_margin", Label = "球队色差最小余量", Default = "10" },
        new() { Key = "expected_players", Label = "预期场上球员数（仅核对）", Default = "22" },
        new() { Key = "show_non_players", Label = "待确认与排除人员", Kind = "choice", Default = "隐藏", Choices = ["隐藏", "显示"] },
        new() { Key = "show_ball_boxes", Kind = "hidden", Default = "true" },
        new() { Key = "show_referee_boxes", Kind = "hidden", Default = "true" },
        new() { Key = "show_team_a_boxes", Kind = "hidden", Default = "true" },
        new() { Key = "show_team_b_boxes", Kind = "hidden", Default = "true" },
        new() { Key = "report_dir", Label = "统计JSON保存目录（可选）", Kind = "folder", Default = "" },
        new() { Key = "calibration_json", Label = "", Kind = "hidden", Default = "" },
        new() { Key = "pitch_roi_json", Label = "", Kind = "hidden", Default = "" },
        new() { Key = "team_a_color", Label = "", Kind = "hidden", Default = "#E02030" },
        new() { Key = "team_b_color", Label = "", Kind = "hidden", Default = "#F0F0F0" },
        new() { Key = "team_colors_confirmed", Label = "", Kind = "hidden", Default = "false" },
        new() { Key = "keeper_a_color", Label = "", Kind = "hidden", Default = "" },
        new() { Key = "keeper_b_color", Label = "", Kind = "hidden", Default = "" },
        new() { Key = "events_json", Label = "", Kind = "hidden", Default = "[]" }
    ];
    private readonly Dictionary<string, string> _params = StaticParamDefs.ToDictionary(p => p.Key, p => p.Default ?? "");
    private readonly MatchStatistics _statistics = new();
    private readonly Dictionary<int, (string Team, string Candidate, int Count)> _teams = new();
    private readonly Dictionary<int, string> _frameTeams = new();
    private string _teamStream = "";
    private double _teamTime = -1;
    public FootballAnalysisNode(string name, Dictionary<string, string>? init = null)
    {
        Name = name;
        if (init != null)
        {
            foreach (var pair in init) _params[pair.Key] = pair.Value;
            if (!init.ContainsKey("team_colors_confirmed") && init.ContainsKey("team_a_color") && init.ContainsKey("team_b_color"))
                _params["team_colors_confirmed"] = "true";
        }
    }
    public string Name { get; set; }
    public string BaseDirectory { get; set; } = Directory.GetCurrentDirectory();
    public string Type => "FootballAnalysis";
    public void Initialize(PluginInitializationContext context) => BaseDirectory = context.BaseDirectory;
    public bool Enabled { get; set; } = true;
    public IReadOnlyList<ParamDef> ParamDefs => StaticParamDefs;
    public IReadOnlyDictionary<string, string> Params => _params;
    public void SetParam(string key, string value)
    {
        if (_params.GetValueOrDefault(key) == value) return;
        _params[key] = value;
        if (key is not ("events_json" or "play_state" or "a_direction" or "team_a" or "team_b" or "report_dir"
            or "show_ball_boxes" or "show_team_a_boxes" or "show_team_b_boxes" or "show_referee_boxes")) Dispose();
    }
    public NodeResult Run(Mat bgr, PipelineRunContext ctx)
    {
        var source = _params["source"];
        bool Display(string key) => bool.TryParse(_params[key], out var value) ? value
            : throw new InvalidDataException($"识别框显示设置无效: {key}");
        var showBall = Display("show_ball_boxes");
        var showA = Display("show_team_a_boxes");
        var showB = Display("show_team_b_boxes");
        var showReferee = Display("show_referee_boxes");
        if (_params["a_direction"] is not ("向右" or "向左") || _params["play_state"] is not ("比赛中" or "死球" or "暂停"))
            throw new InvalidDataException("进攻方向或比赛状态无效");
        if (!ctx.Results.TryGetValue(source, out var upstream) || !upstream.Values.TryGetValue("tracks_json", out var json)
            || !ctx.Images.TryGetValue(source, out var image) || image.Empty()) throw new InvalidDataException("足球分析需要上游跟踪图像与tracks_json");
        if (!double.TryParse(upstream.Values.GetValueOrDefault("timestamp_ms"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)
            || !double.IsFinite(ms) || ms < 0 || string.IsNullOrWhiteSpace(upstream.Values.GetValueOrDefault("stream_id")))
            throw new InvalidDataException("统计需要有效图像时间戳和流编号，不能用执行耗时代替比赛时间");
        var tracks = JsonSerializer.Deserialize<List<FootballTrack>>(json) ?? [];
        if (_teamStream != upstream.Values["stream_id"] || ms < _teamTime) _teams.Clear();
        var newTeamFrame = ms != _teamTime || _teamStream != upstream.Values["stream_id"];
        if (newTeamFrame) _frameTeams.Clear();
        _teamStream = upstream.Values["stream_id"]; _teamTime = ms;
        foreach (var id in _teams.Keys.Where(id => !tracks.Any(t => t.Id == id)).ToArray()) _teams.Remove(id);
        if (tracks.Count > 1000 || tracks.Any(t => t.Id <= 0 || !double.IsFinite(t.Cx) || !double.IsFinite(t.Cy)
            || !double.IsFinite(t.Width) || !double.IsFinite(t.Height) || t.Width <= 0 || t.Height <= 0
            || !double.IsFinite(t.Confidence) || t.Confidence < 0 || t.Confidence > 1)) throw new InvalidDataException("跟踪数据无效");
        var rules = new FootballRules(N("pitch_length", 105, 20, 150), N("pitch_width", 68, 10, 100), N("possession_radius", 2, .1, 10),
            N("ambiguity", .5, .01, 5), N("confirm_seconds", .3, 0, 5), N("max_gap", .5, .01, 10), N("unknown_timeout", 2, .1, 10),
            N("danger_depth", 30, 1, 75), N("danger_width", 44, 1, 100), _params["a_direction"] == "向右");
        if (rules.DangerDepth > rules.Length / 2 || rules.DangerWidth > rules.Width) throw new InvalidDataException("危险区域超出球场范围");
        var ballConfidence = N("ball_conf", .25, 0, 1);
        if (_params["possession_mode"] is not ("米制标定" or "画面近邻估计")) throw new InvalidDataException("球权计算方式无效");
        var imagePossession = _params["possession_mode"] == "画面近邻估计";
        var events = FootballData.MergeEvents(FootballData.Events(upstream.Values.GetValueOrDefault("events_json", "[]")), FootballData.Events(_params["events_json"]));
        using var normalized = FootballData.NormalizeImage(image);
        FieldMapper? mapper = null;
        FieldMapper? pitchMask = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(_params["calibration_json"]))
                mapper = new FieldMapper(JsonSerializer.Deserialize<FieldCalibration>(_params["calibration_json"]) ?? throw new InvalidDataException("标定数据为空"),
                    rules.Length, rules.Width, image.Width, image.Height);
            if (!string.IsNullOrWhiteSpace(_params["pitch_roi_json"]))
                pitchMask = new FieldMapper(JsonSerializer.Deserialize<FieldCalibration>(_params["pitch_roi_json"]) ?? throw new InvalidDataException("球场筛选区域为空"),
                    1, 1, image.Width, image.Height);
            var expected = N("expected_players", 22, 1, 100);
            if (!bool.TryParse(_params["team_colors_confirmed"], out var teamsConfirmed)) throw new InvalidDataException("球队颜色确认状态无效");
            if (expected != Math.Truncate(expected)) throw new InvalidDataException("预期球员人数必须为整数");
            if (_params["show_non_players"] is not ("隐藏" or "显示")) throw new InvalidDataException("人员显示设置无效");
            var aColor = Lab(_params["team_a_color"]); var bColor = Lab(_params["team_b_color"]);
            var keeperA = string.IsNullOrWhiteSpace(_params["keeper_a_color"]) ? (Scalar?)null : Lab(_params["keeper_a_color"]);
            var keeperB = string.IsNullOrWhiteSpace(_params["keeper_b_color"]) ? (Scalar?)null : Lab(_params["keeper_b_color"]);
            var refereeColor = string.IsNullOrWhiteSpace(_params["referee_color"]) ? (Scalar?)null : Lab(_params["referee_color"]);
            if (Distance(aColor, bColor) < N("color_margin", 10, 1, 100)) throw new InvalidDataException("两队球衣样本过于接近，请重新取色");
            var observations = new List<FootballTrack>();
            var excluded = new List<FootballTrack>();
            foreach (var track in tracks)
            {
                if (FootballData.IsBall(track.ClassName) && track.Confidence < ballConfidence) continue;
                var ball = FootballData.IsBall(track.ClassName);
                var footY = ball ? track.Cy : track.Cy + track.Height / 2;
                var point = mapper?.Map(track.Cx, footY);
                var maskPoint = pitchMask?.Map(track.Cx, footY);
                var outside = maskPoint != null ? maskPoint.X < 0 || maskPoint.X > 1 || maskPoint.Y < 0 || maskPoint.Y > 1
                    : point != null && (point.X < 0 || point.X > rules.Length || point.Y < 0 || point.Y > rules.Width);
                var isKeeper = track.ClassName.Equals("goalkeeper", StringComparison.OrdinalIgnoreCase) || track.ClassName == "守门员";
                var greenKit = IsGreenKit(_params["team_a_color"]) || IsGreenKit(_params["team_b_color"])
                    || isKeeper && (IsGreenKit(_params["keeper_a_color"]) || IsGreenKit(_params["keeper_b_color"]));
                var shirt = !ball ? ShirtColor.SampleLab(normalized, track, !greenKit) : null;
                var referee = FootballData.IsReferee(track.ClassName) || (shirt is { } sc && refereeColor is { } rc
                    && Distance(sc, rc) < N("color_distance", 65, 1, 255)
                    && Distance(sc, rc) + N("color_margin", 10, 1, 100) < Math.Min(Distance(sc, aColor), Distance(sc, bColor)));
                var team = !outside && !referee && FootballData.IsPlayer(track.ClassName) ? Team(shirt, aColor, bColor, isKeeper ? keeperA : null, isKeeper ? keeperB : null) : "Unknown";
                if (team != "Unknown" && newTeamFrame)
                {
                    if (!_teams.TryGetValue(track.Id, out var state)) _teams[track.Id] = (team, team, 1);
                    else if (state.Team != team)
                    {
                        var count = state.Candidate == team ? state.Count + 1 : 1;
                        _teams[track.Id] = count >= 3 ? (team, team, count) : (state.Team, team, count);
                        if (count < 3) team = "Unknown";
                    }
                    else _teams[track.Id] = (team, team, 1);
                }
                if (!newTeamFrame && _frameTeams.TryGetValue(track.Id, out var cachedTeam)) team = cachedTeam;
                else _frameTeams[track.Id] = team;
                var role = ball ? "ball" : outside ? "outside" : referee ? "referee"
                    : !FootballData.IsPlayer(track.ClassName) ? "other" : team == "Unknown" ? "unassigned"
                    : track.ClassName.Equals("goalkeeper", StringComparison.OrdinalIgnoreCase) || track.ClassName == "守门员" ? "goalkeeper" : "player";
                var observation = track with { Team = team, Role = role, FieldX = point?.X, FieldY = point?.Y };
                if (role is "outside" or "referee" or "other") excluded.Add(observation);
                else observations.Add(observation);
            }
            var imageOwner = imagePossession ? ImageOwner(observations) : null;
            var snapshot = _statistics.Update(upstream.Values["stream_id"], ms / 1000, observations, rules, events,
                _params["play_state"] == "比赛中" && (mapper != null || imagePossession) && teamsConfirmed, imageOwner);
            var output = new NodeResult { OutputImage = image.Clone() };
            FootballData.CopyTiming(upstream, output);
            output.Values["football_tracks_json"] = JsonSerializer.Serialize(observations);
            output.Values["excluded_tracks_json"] = JsonSerializer.Serialize(excluded);
            output.Values["statistics_json"] = JsonSerializer.Serialize(snapshot);
            output.Values["events_json"] = JsonSerializer.Serialize(events);
            foreach (var key in new[] { "goal_event_state", "goal_candidate_count", "candidate_events_path", "evidence_error" })
                if (upstream.Values.TryGetValue(key, out var eventValue)) output.Values[key] = eventValue;
            if (output.Values.ContainsKey("goal_candidate_count"))
            {
                var pendingGoals = events.Count(e => e.Type == "goal" && e.Status == "candidate" && e.Seconds <= ms / 1000);
                output.Values["goal_pending_count"] = pendingGoals.ToString(CultureInfo.InvariantCulture);
                if (pendingGoals == 0 && events.Any(e => e.Source == "goal_line_candidate" && e.Status is "confirmed" or "rejected" && e.Seconds <= ms / 1000))
                    output.Values["goal_event_state"] = "越线候选已审核";
            }
            var observedTime = snapshot.ASeconds + snapshot.BSeconds + snapshot.UnknownSeconds;
            var coverage = observedTime > 0 ? (snapshot.ASeconds + snapshot.BSeconds) * 100 / observedTime : 0;
            var possessionEnough = snapshot.ASeconds + snapshot.BSeconds >= N("min_possession_seconds", 2, 0, 600)
                && coverage >= N("min_possession_coverage", 30, 0, 100);
            var metrics = FootballMetrics.Build(snapshot, events, ms / 1000, mapper != null && !imagePossession, teamsConfirmed, imagePossession)
                .Select(metric => metric.Key == "possession" && metric.A.HasValue && !possessionEnough
                    ? metric with { A = null, B = null, Status = "有效样本不足" } : metric).ToArray();
            output.Values["match_metrics_json"] = JsonSerializer.Serialize(metrics);
            output.Values["rule_statistics_available"] = (mapper != null && teamsConfirmed && snapshot.ASeconds + snapshot.BSeconds > 0).ToString().ToLowerInvariant();
            output.Values["team_a_name"] = _params["team_a"];
            output.Values["team_b_name"] = _params["team_b"];
            output.Values["team_a_color"] = _params["team_a_color"];
            output.Values["team_b_color"] = _params["team_b_color"];
            output.Values["team_assignment_state"] = teamsConfirmed ? "颜色已确认（颜色规则分类）" : "颜色未确认，仅候选分类";
            var balls = observations.Where(t => FootballData.IsBall(t.ClassName)).ToArray();
            Set("ball_count", balls.Length);
            Set("ball_confidence", balls.Select(t => t.Confidence).DefaultIfEmpty().Max());
            output.Values["ball_state"] = balls.Length == 0 ? "未检出" : balls.Length == 1 ? "已检出" : "多候选待消歧";
            output.Values["ball_tracking_state"] = upstream.Values.GetValueOrDefault("ball_unconfirmed_count", "0") != "0"
                ? "含实测候选，跟踪身份未稳定" : balls.Length > 0 ? "已关联实测足球" : "无实测足球，不用预测填补";
            output.Values["readiness_summary"] = $"足球{output.Values["ball_state"]} · {(mapper == null ? "球场未标定" : "球场已标定")} · {(teamsConfirmed ? "球队颜色已确认" : "球队颜色待确认")}";
            output.Values["calibrated"] = (mapper != null).ToString().ToLowerInvariant();
            var modelClasses = upstream.Values.TryGetValue("model_classes_json", out var classJson)
                ? JsonSerializer.Deserialize<string[]>(classJson) : null;
            output.Values["referee_model_supported"] = modelClasses == null ? "unknown" : modelClasses.Any(FootballData.IsReferee).ToString().ToLowerInvariant();
            output.Values["possession"] = snapshot.Possession;
            output.Values["possession_method"] = _params["possession_mode"];
            Set("possession_coverage_pct", coverage);
            output.Values["possession_available"] = ((mapper != null || imagePossession) && teamsConfirmed && possessionEnough).ToString().ToLowerInvariant();
            Set("team_a_count", observations.Count(t => t.Team == "A"));
            Set("team_b_count", observations.Count(t => t.Team == "B"));
            Set("unassigned_players", observations.Count(t => FootballData.IsPlayer(t.ClassName) && t.Team == "Unknown"));
            var playerCount = observations.Count(t => FootballData.IsPlayer(t.ClassName) && t.Team is "A" or "B");
            Set("player_count", playerCount);
            Set("expected_players", expected);
            Set("referee_count", excluded.Count(t => t.Role == "referee"));
            Set("outside_count", excluded.Count(t => t.Role == "outside"));
            output.Values["pitch_filter_enabled"] = (pitchMask != null || mapper != null).ToString().ToLowerInvariant();
            output.Values["player_count_status"] = playerCount == expected ? "人数匹配（非准确率验证）" : "人数未匹配：可能遮挡、漏检或误检";
            Set("possession_a_pct", snapshot.APercent); Set("possession_b_pct", snapshot.BPercent);
            Set("possession_a_seconds", snapshot.ASeconds); Set("possession_b_seconds", snapshot.BSeconds); Set("unknown_seconds", snapshot.UnknownSeconds);
            Set("inactive_seconds", snapshot.InactiveSeconds);
            Set("attacks_a", snapshot.AAttacks); Set("attacks_b", snapshot.BAttacks); Set("dangerous_a", snapshot.ADangerous); Set("dangerous_b", snapshot.BDangerous);
            Set("candidate_events", snapshot.CandidateEvents);
            foreach (var (key, count) in snapshot.Confirmed) Set(key.ToLowerInvariant(), count);
            var summary = $"{_params["team_a"]} {snapshot.Confirmed["goal_A"]}:{snapshot.Confirmed["goal_B"]} {_params["team_b"]} | "
                + $"控球 {snapshot.APercent:F1}% / {snapshot.BPercent:F1}% | 进攻 {snapshot.AAttacks}/{snapshot.BAttacks} | 危险 {snapshot.ADangerous}/{snapshot.BDangerous}";
            summary += $" | 角球 {snapshot.Confirmed["corner_A"]}/{snapshot.Confirmed["corner_B"]} | 黄牌 {snapshot.Confirmed["yellow_A"]}/{snapshot.Confirmed["yellow_B"]} | 红牌 {snapshot.Confirmed["red_A"]}/{snapshot.Confirmed["red_B"]}";
            output.Values["match_summary"] = imagePossession ? $"画面近邻估计：{(possessionEnough && teamsConfirmed ? $"控球 {snapshot.APercent:F1}% / {snapshot.BPercent:F1}%" : "有效球权样本不足")} · 有效覆盖 {output.Values["possession_coverage_pct"]}% · 进攻区域统计未启用"
                : mapper == null ? "未标定：仅球队识别，球权及进攻统计不可用" : summary;
            output.Values["match_summary"] += $" | 已归队 {playerCount}/{expected:0} · 待确认 {output.Values["unassigned_players"]} · 裁判候选 {output.Values["referee_count"]} · 场外 {output.Values["outside_count"]}";
            output.Values["match_summary"] += $" | {_params["team_a"]} {output.Values["team_a_count"]} / {_params["team_b"]} {output.Values["team_b_count"]} | 足球{output.Values["ball_state"]}";
            if (!teamsConfirmed) output.Values["match_summary"] += " | 球队颜色未确认";
            if (pitchMask == null && mapper == null) output.Values["match_summary"] += " | 未设置球场筛选区域";
            if (output.Values["referee_model_supported"] == "false") output.Values["match_summary"] += " | 当前模型无独立裁判类别";
            var visible = _params["show_non_players"] == "显示" ? observations.Concat(excluded) : observations.Where(t => t.Role is "player" or "goalkeeper" or "ball");
            foreach (var t in visible.Where(t => t.Role switch
            {
                "ball" => showBall,
                "referee" => showReferee,
                "player" or "goalkeeper" when t.Team == "A" => showA,
                "player" or "goalkeeper" when t.Team == "B" => showB,
                _ => true
            }))
                output.Annotations.Add(new() { Box = new Rect((int)(t.Cx - t.Width / 2), (int)(t.Cy - t.Height / 2),
                Math.Max(1, (int)t.Width), Math.Max(1, (int)t.Height)), Label = t.Role == "ball" ? $"足球 {t.Confidence:F2}"
                    : $"#{t.Id} " + (t.JerseyNumber is { } number ? $"号码{number} " : "") + (t.Role switch
                    {
                        "player" => t.Team == "A" ? _params["team_a"] : _params["team_b"],
                        "goalkeeper" => (t.Team == "A" ? _params["team_a"] : _params["team_b"]) + "门将",
                        "referee" => "裁判候选",
                        "outside" => "场外",
                        _ => "待确认"
                    }),
                Kind = t.Team == "A" ? NodeShapeKind.Ok : NodeShapeKind.Info });
            output.Annotations.Add(new() { Polys = [[new Point(8, 30)]],
                Label = $"{_params["team_a"]} {output.Values["team_a_count"]}人 | {_params["team_b"]} {output.Values["team_b_count"]}人 | {output.Values["readiness_summary"]}" });
            if (!string.IsNullOrWhiteSpace(_params["report_dir"]))
            {
                var folder = Path.GetFullPath(Path.Combine(BaseDirectory, _params["report_dir"])); Directory.CreateDirectory(folder);
                var filename = string.Concat(Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".json";
                var target = Path.Combine(folder, filename); var temporary = target + ".tmp_" + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllText(temporary, JsonSerializer.Serialize(new { version = 1, stream = upstream.Values["stream_id"], timestamp_ms = ms,
                        calibrated = mapper != null, teams_confirmed = teamsConfirmed, rules, statistics = snapshot, metrics,
                        events_source = "reviewed_records_with_optional_automatic_candidates", events, values = output.Values }, new JsonSerializerOptions { WriteIndented = true }));
                    File.Move(temporary, target, true); output.Values["report_path"] = target;
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            return output;
            void Set(string key, double value) => output.Values[key] = value.ToString("0.###", CultureInfo.InvariantCulture);
        }
        finally { mapper?.Dispose(); pitchMask?.Dispose(); }
    }
    private double N(string key, double value, double min, double max) => FootballData.Number(_params, key, value, min, max);
    private string? ImageOwner(IReadOnlyList<FootballTrack> observations)
    {
        var balls = observations.Where(t => FootballData.IsBall(t.ClassName)).ToArray();
        if (balls.Length != 1) return "Unknown";
        var ball = balls[0];
        double DistanceTo(string team) => observations.Where(t => t.Team == team && t.Role is "player" or "goalkeeper")
            .Select(t => Math.Sqrt(Math.Pow(t.Cx - ball.Cx, 2) + Math.Pow(t.Cy + t.Height / 2 - ball.Cy, 2)) / t.Height)
            .DefaultIfEmpty(double.PositiveInfinity).Min();
        var a = DistanceTo("A"); var b = DistanceTo("B");
        return Math.Min(a, b) <= N("image_radius", .8, .1, 2) && Math.Abs(a - b) >= N("image_ambiguity", .2, .01, 2) ? a < b ? "A" : "B" : "Unknown";
    }
    private string Team(Scalar? sampled, Scalar a, Scalar b, Scalar? keeperA, Scalar? keeperB)
    {
        if (sampled is not { } color) return "Unknown";
        var da = Distance(color, a); var db = Distance(color, b);
        if (keeperA is { } ka) da = Math.Min(da, Distance(color, ka));
        if (keeperB is { } kb) db = Math.Min(db, Distance(color, kb));
        return Math.Min(da, db) <= N("color_distance", 65, 1, 255) && Math.Abs(da - db) >= N("color_margin", 10, 1, 100)
            ? da < db ? "A" : "B" : "Unknown";
    }
    private static Scalar Lab(string hex)
    {
        if (hex.Length != 7 || hex[0] != '#' || !int.TryParse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            throw new InvalidDataException("球衣颜色必须是#RRGGBB，请在设置窗口取色");
        using var pixel = new Mat(1, 1, MatType.CV_8UC3, new Scalar(rgb & 255, (rgb >> 8) & 255, (rgb >> 16) & 255));
        using var lab = new Mat(); Cv2.CvtColor(pixel, lab, ColorConversionCodes.BGR2Lab); return Cv2.Mean(lab);
    }
    private static bool IsGreenKit(string hex)
    {
        if (hex.Length != 7 || !int.TryParse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return false;
        var b = rgb & 255; var g = (rgb >> 8) & 255; var r = (rgb >> 16) & 255;
        return g > r * 1.1 && g > b * 1.15;
    }
    private static double Distance(Scalar a, Scalar b) => Math.Sqrt(Math.Pow(a.Val0 - b.Val0, 2) + Math.Pow(a.Val1 - b.Val1, 2) + Math.Pow(a.Val2 - b.Val2, 2));
    public void Dispose() { _statistics.Reset(); _teams.Clear(); _frameTeams.Clear(); _teamStream = ""; _teamTime = -1; }
}
