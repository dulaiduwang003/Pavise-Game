using System;
using System.Text;

namespace PaviseApp
{
    internal static class AiTuningPrompt
    {
        internal static string Build(string hardware, string features, string goals)
        {
            if (string.IsNullOrWhiteSpace(features)) throw new ArgumentException("The complete feature description is required.", "features");
            if (Lang.Effective == Lang.Portuguese) return BuildPortuguese(hardware, features, goals);
            var stringBuilder = new StringBuilder();
            stringBuilder.AppendLine(Lang.TranslateChinese("按本机配置/需求逐项建议Pavise开/关/保留/按需并给短理由；模式/电源指定选项。"));
            stringBuilder.AppendLine(Lang.TranslateChinese("据目录列条件/代价；缺信息保留并列待补项。不猜实测、不审实现、不写泛泛保证/免责/自行测试建议。"));
            stringBuilder.AppendLine(Lang.TranslateChinese("必给运行模式、电源计划（推荐由软件调度）、后台治理的建议；有英雄联盟时按目录建议借壳启动、对局真无头、压制家族进程与插件清理。"));
            // 英文界面用简体目录 由提示词指定回复语言
            if (Lang.Effective == Lang.TraditionalChinese) stringBuilder.AppendLine("請以繁體中文回答。");
            else if (Lang.Effective != Lang.Chinese) stringBuilder.AppendLine(Lang.Text("", "Answer in English."));
            stringBuilder.AppendLine();
            stringBuilder.AppendLine("Pavise " + App.Version + Lang.TranslateChinese("；快照时间：") + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'"));
            if (!string.IsNullOrWhiteSpace(goals)) stringBuilder.AppendLine(Lang.TranslateChinese("用户补充：") + goals.Trim());
            stringBuilder.AppendLine();
            stringBuilder.AppendLine(Lang.TranslateChinese("【本机配置】"));
            stringBuilder.AppendLine(string.IsNullOrWhiteSpace(hardware) ? Lang.TranslateChinese("硬件未知（未读取）。") : hardware.Trim());
            stringBuilder.AppendLine();
            stringBuilder.AppendLine(Lang.TranslateChinese("【全部功能：用途与使用场景】"));
            stringBuilder.AppendLine(features.Trim());
            // CF_UNICODETEXT 和原生 EDIT 控件都会在内嵌的 NUL 处截断
            return stringBuilder.ToString().Replace('\0', ' ');
        }
        private static string BuildPortuguese(string hardware, string features, string goals)
        {
            var text = new StringBuilder();
            text.AppendLine("Para cada recurso do Pavise, recomende ativar, desativar, manter ou usar conforme a necessidade, com uma breve justificativa baseada neste computador e nos objetivos informados. Indique opções para modo e energia. Responda em português do Brasil.");
            text.AppendLine("Informe as condições e os custos descritos no catálogo. Se faltarem dados, mantenha a configuração e diga quais informações faltam. Não invente medições, não revise a implementação e não inclua garantias, avisos ou sugestões genéricas para testar por conta própria.");
            text.AppendLine("Sempre recomende o modo de execução, o plano de energia (o agendado pelo software é o recomendado) e o controle de segundo plano; se houver League of Legends, recomende conforme o catálogo a inicialização emprestada, o modo sem interface na partida, a supressão dos processos da família e a limpeza de complementos.");
            text.AppendLine();
            text.AppendLine("Pavise " + App.Version + " · instantâneo em " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'"));
            if (!string.IsNullOrWhiteSpace(goals)) text.AppendLine("Objetivos informados: " + goals.Trim());
            text.AppendLine();
            text.AppendLine("【Configuração do computador】");
            text.AppendLine(string.IsNullOrWhiteSpace(hardware) ? "Hardware desconhecido (não foi lido)." : hardware.Trim());
            text.AppendLine();
            text.AppendLine("【Todos os recursos: finalidades e situações de uso】");
            text.AppendLine(features.Trim());
            return text.ToString().Replace('\0', ' ');
        }
    }
}
