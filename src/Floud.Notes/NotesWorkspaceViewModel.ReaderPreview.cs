using System.Globalization;
using System.Text;
using Floud.Notes.Library;
using Skykeep.Sdk;

namespace Floud.Notes;

public sealed partial class NotesWorkspaceViewModel
{
    private const string TablePreviewNoteId = "desk-setup";
    private readonly Dictionary<string, NoteDocument> previewDocuments = new(StringComparer.Ordinal);
    private NoteTable? previewEditedTable;

    private void ShowEditablePreview(NoteEntry note)
    {
        if (!previewDocuments.TryGetValue(note.Id, out liveDocument))
        {
            liveDocument = CreateRichPreviewDocument(note)
                ?? new NoteDocument(note.Id, note.FolderId, note.Title, note.Body, [], note.IsPinned, false, true, null);
        }

        if (!note.IsTrashed && NoteFormattedDraft.CanEdit(liveDocument))
            ShowEditableBody(liveDocument);
        else if (liveDocument.Spans.Count > 0)
            RefreshReaderDocument(liveDocument);
    }

    private static NoteDocument? CreateRichPreviewDocument(NoteEntry note)
    {
        bool isZh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
        return note.Id switch
        {
            "kyoto-trip" => BuildKyotoTripDocument(note, isZh),
            "coffee-brew" => BuildCoffeeBrewDocument(note, isZh),
            "book-notes" => BuildBookNotesDocument(note, isZh),
            "reading-list" => BuildReadingListDocument(note, isZh),
            _ => null,
        };
    }

    private static NoteDocument BuildKyotoTripDocument(NoteEntry note, bool isZh)
    {
        var body = new StringBuilder();
        var spans = new List<NoteSpan>();

        void Add(string text, uint? style = null, uint indent = 0, bool? checklistDone = null,
            bool bold = false, bool italic = false, bool underline = false,
            string? link = null, bool highlight = false, uint? color = null)
        {
            spans.Add(new NoteSpan((uint)body.Length, (uint)text.Length, style, indent, checklistDone,
                bold, italic, underline, false, link, null, highlight, color));
            body.Append(text);
        }

        Add(note.Title + "\n", style: 0);
        if (isZh)
        {
            Add("清早七点沿 ");
            Add("哲学之道", bold: true);
            Add(" 步行至南禅寺，避开人流，顺路在 ");
            Add("Blue Bottle", italic: true);
            Add(" 喝一杯手冲。\n\n");

            Add("行前准备\n", style: 1);
            Add("确认关西往返航班与南禅寺附近酒店预订\n", style: 103, checklistDone: true);
            Add("离线保存京都巴士线路与哲学之道步行地图\n", style: 103, checklistDone: true);
            Add("提前一周预约先斗町晚餐吧台位\n", style: 103, checklistDone: false);
            Add("检查微单电池、备用 SD 卡与折叠雨伞\n", style: 103, checklistDone: false);
            Add("\n");

            Add("路线备忘\n", style: 1);
            Add("上午：南禅寺水路阁 → 永观堂红叶\n", style: 100);
            Add("午后：鸭川沿岸散步、惠文社一乘寺店\n", style: 100);
            Add("傍晚：先斗町晚餐，散步回住处\n", style: 100);
            Add("\n");

            Add("小贴士：", bold: true);
            Add("永观堂红叶季上午九点前光线最柔和，拍照几乎没有逆光遮挡。", highlight: true, color: 5);
            Add("\n\n");
            const string url = "https://kyoto.travel";
            Add(url + "\n", underline: true, link: url);
            Add("#旅行 #摄影");
        }
        else
        {
            Add("Start at 7:00 AM along the ");
            Add("Philosopher's Path", bold: true);
            Add(" toward Nanzen-ji before the crowds arrive, with a pour-over stop at ");
            Add("Blue Bottle", italic: true);
            Add(".\n\n");

            Add("Pre-trip Checklist\n", style: 1);
            Add("Confirm flights and boutique hotel near Nanzen-ji\n", style: 103, checklistDone: true);
            Add("Save offline Kyoto bus routes and walking trail maps\n", style: 103, checklistDone: true);
            Add("Reserve counter seats in Pontocho one week ahead\n", style: 103, checklistDone: false);
            Add("Pack spare camera battery, SD card, and compact umbrella\n", style: 103, checklistDone: false);
            Add("\n");

            Add("Route Highlights\n", style: 1);
            Add("Morning: Nanzen-ji Aqueduct & Eikan-do maples\n", style: 100);
            Add("Afternoon: Kamo River walk & Keibunsha bookstore\n", style: 100);
            Add("Evening: Dinner along Pontocho alley\n", style: 100);
            Add("\n");

            Add("Tip: ", bold: true);
            Add("Arrive at Eikan-do before 9:00 AM for soft morning light without tour groups.", highlight: true, color: 5);
            Add("\n\n");
            const string url = "https://kyoto.travel";
            Add(url + "\n", underline: true, link: url);
            Add("#travel #photography");
        }

        return new NoteDocument(note.Id, note.FolderId, note.Title, body.ToString(), spans, note.IsPinned, false, true, null);
    }

    private static NoteDocument BuildCoffeeBrewDocument(NoteEntry note, bool isZh)
    {
        var body = new StringBuilder();
        var spans = new List<NoteSpan>();

        void Add(string text, uint? style = null, bool bold = false, bool italic = false, bool highlight = false, uint? color = null)
        {
            spans.Add(new NoteSpan((uint)body.Length, (uint)text.Length, style, 0, null,
                bold, italic, false, false, null, null, highlight, color));
            body.Append(text);
        }

        Add(note.Title + "\n", style: 0);
        if (isZh)
        {
            Add("埃塞俄比亚耶加雪菲 · 水洗处理\n\n", italic: true, color: 1);
            Add("基础比例\n", style: 1);
            Add("粉量 15g", bold: true);
            Add(" / ");
            Add("水温 92°C", bold: true);
            Add(" / ");
            Add("粉水比 1:15", bold: true);
            Add("（V60 锥形滤杯）\n\n");

            Add("注水节奏\n", style: 1);
            Add("0:00 闷蒸 35g，静置 30 秒充分排气\n", style: 102);
            Add("0:30 中心绕圈平稳注水至 135g\n", style: 102);
            Add("1:15 第二段轻柔注水至 225g，总时长约 2:05\n", style: 102);
            Add("\n");
            Add("尾段茉莉花香与柑橘酸质非常干净", highlight: true, color: 5);
            Add("，放凉至 60°C 左右甜感更明显。\n\n#生活");
        }
        else
        {
            Add("Ethiopia Yirgacheffe · Washed Process\n\n", italic: true, color: 1);
            Add("Base Ratio\n", style: 1);
            Add("15g dose", bold: true);
            Add(" / ");
            Add("92°C water", bold: true);
            Add(" / ");
            Add("1:15 ratio", bold: true);
            Add(" (V60 dripper)\n\n");

            Add("Pour Schedule\n", style: 1);
            Add("0:00 Bloom 35g and rest for 30 seconds\n", style: 102);
            Add("0:30 Steady circular pour to 135g\n", style: 102);
            Add("1:15 Gentle second pour to 225g, drawdown ~2:05\n", style: 102);
            Add("\n");
            Add("Clean jasmine aroma with crisp bergamot acidity", highlight: true, color: 5);
            Add(", sweeter as it cools around 60°C.\n\n#life");
        }

        return new NoteDocument(note.Id, note.FolderId, note.Title, body.ToString(), spans, note.IsPinned, false, true, null);
    }

    private static NoteDocument BuildBookNotesDocument(NoteEntry note, bool isZh)
    {
        var body = new StringBuilder();
        var spans = new List<NoteSpan>();

        void Add(string text, uint? style = null, bool bold = false, bool italic = false, uint? color = null)
        {
            spans.Add(new NoteSpan((uint)body.Length, (uint)text.Length, style, 0, null,
                bold, italic, false, false, null, null, false, color));
            body.Append(text);
        }

        Add(note.Title + "\n", style: 0);
        if (isZh)
        {
            Add("好的设计不需要说明书——");
            Add("示能（Affordance）", bold: true);
            Add("、");
            Add("意符（Signifier）", bold: true);
            Add(" 与 ");
            Add("即时反馈", bold: true);
            Add(" 共同构成了直觉体验。\n\n");

            Add("当用户犯错时，往往不是用户的问题，而是系统没有把当前状态与操作约束清晰地呈现出来。\n\n", italic: true, color: 1);
            Add("实践备忘\n", style: 1);
            Add("高频操作直接可见，低频操作收纳进次级菜单\n", style: 100);
            Add("危险动作提供清晰确认或可撤销的浮动提示\n", style: 100);
            Add("\n#书单 #设计");
        }
        else
        {
            Add("Great design needs no manual — ");
            Add("affordances", bold: true);
            Add(", ");
            Add("signifiers", bold: true);
            Add(", and ");
            Add("timely feedback", bold: true);
            Add(" work together to build effortless intuition.\n\n");

            Add("When users make mistakes, the system usually failed to make state and constraints visible.\n\n", italic: true, color: 1);
            Add("Takeaways\n", style: 1);
            Add("Keep primary actions immediately visible and tuck secondary options away\n", style: 100);
            Add("Pair destructive actions with clear confirmation or undoable toasts\n", style: 100);
            Add("\n#books #design");
        }

        return new NoteDocument(note.Id, note.FolderId, note.Title, body.ToString(), spans, note.IsPinned, false, true, null);
    }

    private static NoteDocument BuildReadingListDocument(NoteEntry note, bool isZh)
    {
        var body = new StringBuilder();
        var spans = new List<NoteSpan>();

        void Add(string text, uint? style = null, bool? checklistDone = null, bool italic = false)
        {
            spans.Add(new NoteSpan((uint)body.Length, (uint)text.Length, style, 0, checklistDone,
                false, italic, false, false, null, null, false, null));
            body.Append(text);
        }

        Add(note.Title + "\n", style: 0);
        if (isZh)
        {
            Add("每读完一本整理三点可迁移的思考模型。\n\n", italic: true);
            Add("《建筑的永恒之道》— 克里斯托弗·亚历山大\n", style: 103, checklistDone: true);
            Add("《平面设计中的网格系统》— 约瑟夫·米勒-布罗克曼\n", style: 103, checklistDone: true);
            Add("《设计中的设计》— 原研哉\n", style: 103, checklistDone: false);
            Add("《失控》— 凯文·凯利\n", style: 103, checklistDone: false);
            Add("\n#书单");
        }
        else
        {
            Add("Capture three transferable mental models after each book.\n\n", italic: true);
            Add("The Timeless Way of Building — Christopher Alexander\n", style: 103, checklistDone: true);
            Add("Grid Systems in Graphic Design — Josef Müller-Brockmann\n", style: 103, checklistDone: true);
            Add("Designing Design — Kenya Hara\n", style: 103, checklistDone: false);
            Add("Out of Control — Kevin Kelly\n", style: 103, checklistDone: false);
            Add("\n#books");
        }

        return new NoteDocument(note.Id, note.FolderId, note.Title, body.ToString(), spans, note.IsPinned, false, true, null);
    }

    private void ShowRichPreview(NoteEntry note)
    {
        bool isZh = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
        const string attachmentId = "preview-desk-table";
        var body = new StringBuilder();
        var spans = new List<NoteSpan>();

        void Add(string text, uint? style = null, bool bold = false, bool italic = false, string? attachment = null)
        {
            spans.Add(new NoteSpan((uint)body.Length, (uint)text.Length, style, 0, null,
                bold, italic, false, false, null, attachment, false, null));
            body.Append(text);
        }

        Add(note.Title + "\n", style: 0);
        if (isZh)
        {
            Add("以 ");
            Add("无视觉干扰", bold: true);
            Add(" 为核心，减少线缆暴露，统一 ");
            Add("阳极氧化铝与胡桃木", italic: true);
            Add(" 材质。\n\n");
            Add("设备与改造进度\n", style: 1);
            Add("\uFFFC", attachment: attachmentId);
            Add("\n");
            Add("将高频操作收敛至键盘快捷键，夜间保持低亮度暖光环境。\n", style: 100);
            Add("\n#设计 #效率");
        }
        else
        {
            Add("Focus on ");
            Add("calm visual hierarchy", bold: true);
            Add(": zero visible cables, pairing ");
            Add("matte anodized aluminum with warm walnut", italic: true);
            Add(".\n\n");
            Add("Hardware & Upgrade Tracker\n", style: 1);
            Add("\uFFFC", attachment: attachmentId);
            Add("\n");
            Add("Consolidate frequent actions into predictable keyboard shortcuts.\n", style: 100);
            Add("\n#design #workflow");
        }

        liveDocument = previewDocuments.GetValueOrDefault(note.Id)
            ?? new NoteDocument(note.Id, note.FolderId, note.Title, body.ToString(), spans,
                note.IsPinned, false, true, null);

        string[][] rows = isZh
            ? [
                ["类别", "当前方案", "状态"],
                ["显示器", "27 英寸 4K 高分屏", "已到位"],
                ["照明", "暖光无眩光屏幕挂灯", "已到位"],
                ["理线", "桌下隐藏供电与音频槽", "调整中"],
            ]
            : [
                ["Category", "Setup", "Status"],
                ["Display", "27\" 4K HiDPI Monitor", "Done"],
                ["Lighting", "Warm Monitor Light Bar", "Done"],
                ["Cables", "Under-desk Power & Audio Tray", "In progress"],
            ];

        NoteTable table = previewEditedTable ?? new(attachmentId, rows);
        readerAttachments = new Dictionary<string, ReaderAttachment>
        {
            [attachmentId] = new ReaderAttachment(Text("ReaderTableUnavailable"), table)
        };
        RefreshReaderDocument(liveDocument);
    }
}
