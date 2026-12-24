using System;
using System.Threading.Tasks;

namespace DirtRadio;

internal static class Quality
{
    internal const string Manual="В плеере: Настройки звука → Превосходное. Автовыбор не подтверждён.";
    internal static async Task<string> SelectSuperb(Yandex player)
    {
        int generation=player.Generation;
        bool Current()=> !player.IsDisposed && player.Active && player.Generation==generation;
        try {
            if(!Current() || !await player.QualityStage("open")) return Manual;
            for(int i=0; i<10; ++i) {
                await Task.Delay(140);
                if(!Current()) break;
                if(await player.QualityStage("check")) {
                    if(Current()) await player.QualityStage("close");
                    return "«Превосходное» подтверждено в плеере. Качество зависит от записи.";
                }
                if(i==1 && Current()) await player.QualityStage("choose");
            }
        } catch (Exception) {return Manual;}
        return Manual;
    }
}
