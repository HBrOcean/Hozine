using System.Text.RegularExpressions;

namespace Hozine.Core.Services.Modrinth;

/// <summary>
/// Modrinth 只按英文索引，直接搜「钠」「小地图」通常什么都搜不到。
/// 这里把常见中文说法映射成对应的英文关键词，剩下的内容原样保留。
/// </summary>
public static class KeywordTranslator
{
    // 按词长从长到短替换，避免「优化」被拆成「优」「化」
    private static readonly (string Chinese, string English)[] Map =
    {
        ("物品管理器", "jei"), ("合成表", "jei recipe"), ("小地图", "minimap"),
        ("光影包", "shader"), ("光影", "shader"), ("着色器", "shader"),
        ("资源包", "resourcepack"), ("数据包", "datapack"), ("整合包", "modpack"),
        ("钠", "sodium"), ("锂", "lithium"), ("铷", "rubidium"),
        ("优化", "optimization"), ("性能", "performance"), ("加速", "performance"),
        ("家具", "furniture"), ("装饰", "decoration"), ("建筑", "building"),
        ("科技", "tech"), ("工业", "industrial"), ("机械", "machine"), ("能源", "energy"),
        ("管道", "pipe"), ("流体", "fluid"), ("电力", "electric"),
        ("魔法", "magic"), ("符文", "rune"), ("法术", "spell"),
        ("冒险", "adventure"), ("地牢", "dungeon"), ("维度", "dimension"),
        ("农业", "farming"), ("作物", "crop"), ("食物", "food"), ("厨房", "cooking"),
        ("小怪", "mob"), ("生物", "mob"), ("怪物", "mob"), ("动物", "animal"),
        ("背包", "inventory"), ("箱子", "storage"), ("存储", "storage"),
        ("传送", "teleport"), ("地图", "map"), ("指南针", "compass"),
        ("枪械", "gun"), ("武器", "weapon"), ("装备", "equipment"), ("护甲", "armor"),
        ("飞机", "aircraft"), ("汽车", "car"), ("火车", "train"), ("载具", "vehicle"),
        ("附魔", "enchantment"), ("药水", "potion"), ("工具", "tool"),
        ("季节", "seasons"), ("天气", "weather"), ("地形", "terrain"), ("生成", "worldgen"),
        ("汉化", "chinese"), ("中文", "chinese"), ("界面", "ui"), ("音效", "sound"),
        ("村民", "villager"), ("村庄", "village"), ("任务", "quest"),
        ("经济", "economy"), ("商店", "shop"), ("权限", "permission")
    };

    private static readonly Regex HasChinese = new(@"[\u4e00-\u9fff]", RegexOptions.Compiled);

    public static bool ContainsChinese(string? text) => !string.IsNullOrEmpty(text) && HasChinese.IsMatch(text);

    /// <summary>返回翻译后的关键词；没有中文或没有命中词表时原样返回。</summary>
    public static string Translate(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || !HasChinese.IsMatch(input)) return input ?? "";

        var result = input;
        foreach (var (chinese, english) in Map.OrderByDescending(m => m.Chinese.Length))
        {
            if (result.Contains(chinese, StringComparison.Ordinal))
                result = result.Replace(chinese, " " + english + " ", StringComparison.Ordinal);
        }

        // 合并多余空格
        result = Regex.Replace(result, @"\s+", " ").Trim();
        // 全是中文但没命中词表：返回空，让上层提示「换个说法或输英文」
        return HasChinese.IsMatch(result) ? result : result;
    }

    /// <summary>翻译后是否真的发生了变化。</summary>
    public static bool Changed(string? input, string translated) =>
        !string.Equals((input ?? "").Trim(), translated, StringComparison.Ordinal);
}
