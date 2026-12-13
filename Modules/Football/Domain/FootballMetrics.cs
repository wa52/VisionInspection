namespace VisionInspection.Detection.Football;

public sealed record FootballMetric(string Key, string Name, double? A, double? B, string Unit, string Status, string Source);

public static class FootballMetrics
{
    public static IReadOnlyList<FootballMetric> Build(MatchSnapshot snapshot, IReadOnlyList<MatchEvent> events,
        double seconds, bool calibrated, bool teamsConfirmed, bool imagePossession = false)
    {
        FootballMetric Confirmed(string key, string name)
        {
            var hasRecord = events.Any(e => e.Type == key && e.Status == "confirmed" && e.Seconds <= seconds);
            if (key == "red" && (snapshot.Confirmed["red_A"] > 0 || snapshot.Confirmed["red_B"] > 0)) hasRecord = true;
            return new(key, name, hasRecord ? snapshot.Confirmed[$"{key}_A"] : null,
                hasRecord ? snapshot.Confirmed[$"{key}_B"] : null, "个", hasRecord ? "确认记录" : "待确认",
                key == "goal" ? "仅计入已确认进球；二维越线自动候选不直接计分" : "人工确认事件记录，尚未接入自动事件识别");
        }
        var valid = calibrated && teamsConfirmed && snapshot.ASeconds + snapshot.BSeconds > 0;
        var status = !calibrated ? "未标定" : !teamsConfirmed ? "球队未确认" : !valid ? "无有效球权" : "规则估算";
        var possessionValid = (calibrated || imagePossession) && teamsConfirmed && snapshot.ASeconds + snapshot.BSeconds > 0;
        var possessionStatus = imagePossession ? !teamsConfirmed ? "球队未确认" : !possessionValid ? "无有效球权" : "画面近邻估计" : status;
        return [Confirmed("goal", "进球"), Confirmed("yellow", "黄牌"), Confirmed("red", "红牌"), Confirmed("corner", "角球"),
            new("attacks", "进攻次数", valid ? snapshot.AAttacks : null, valid ? snapshot.BAttacks : null, "次", status, "基于有效球权片段与半场推进规则"),
            new("dangerous", "危险进攻", valid ? snapshot.ADangerous : null, valid ? snapshot.BDangerous : null, "次", status, "当前配置的危险区域规则，不是统一行业口径"),
            new("possession", "控球率", possessionValid ? snapshot.APercent : null, possessionValid ? snapshot.BPercent : null, "%", possessionStatus,
                imagePossession ? "画面足球与球员脚点距离/身高近邻估计；不代表真实米制距离；遮挡、争抢和漏检记未知" : "仅累计可判定球权时间，未知与死球时间不强行分配")];
    }
}
