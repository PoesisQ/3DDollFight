using System;
using System.Collections.Generic;

namespace DollFight
{
    [Serializable]
    public sealed class StageDefinition
    {
        public string id, displayName, subtitle, sceneName, previewResource;

        public StageDefinition(string id, string displayName, string subtitle, string sceneName)
        {
            this.id = id; this.displayName = displayName; this.subtitle = subtitle; this.sceneName = sceneName;
            previewResource = "DollFight/StageSets/Previews/" + id;
        }
    }

    /// <summary>The same allowlist drives the visible stage strip and native scene loading.</summary>
    public static class StageCatalog
    {
        public static readonly IReadOnlyList<StageDefinition> All = Array.AsReadOnly(new[] {
            new StageDefinition("underground", "NIGHT QUAY", "雾港夜擂", "DollFight"),
            new StageDefinition("saint-maurice", "THE BELFRY", "余烬钟楼", "SaintMauriceDuel"),
            new StageDefinition("cloud", "STORM DIAL", "风暴星台", "CloudDuel"),
            new StageDefinition("dohyo", "HARBOR DOHYO", "临水土俵", "DollFight"),
            new StageDefinition("orrery", "STONE ORRERY", "星盘石厅", "DollFight")
        });

        public static StageDefinition Get(string id)
        {
            foreach (var stage in All) if (stage.id == id) return stage;
            throw new ArgumentException("Unknown stage ID: " + id, nameof(id));
        }
    }
}
