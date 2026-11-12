from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.style import WD_STYLE_TYPE
from docx.enum.table import WD_CELL_VERTICAL_ALIGNMENT, WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_BREAK, WD_LINE_SPACING
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Inches, Pt, RGBColor


OUT = r"C:\Users\unkno\Documents\Codex\2026-08-14\new-chat\outputs\浩辰CAD图纸库插件-v0.12-使用说明.docx"

BLUE = "1F4D78"
LIGHT_BLUE = "E8EEF5"
LIGHT_GRAY = "F2F4F7"
INK = "1F2933"
MUTED = "5B6770"
ORANGE = "8A5A00"
FONT = "Microsoft YaHei"


def set_cell_shading(cell, fill):
    properties = cell._tc.get_or_add_tcPr()
    shading = properties.find(qn("w:shd"))
    if shading is None:
        shading = OxmlElement("w:shd")
        properties.append(shading)
    shading.set(qn("w:fill"), fill)


def set_cell_margins(cell, top=80, start=120, bottom=80, end=120):
    properties = cell._tc.get_or_add_tcPr()
    margins = properties.first_child_found_in("w:tcMar")
    if margins is None:
        margins = OxmlElement("w:tcMar")
        properties.append(margins)
    for name, value in (("top", top), ("start", start), ("bottom", bottom), ("end", end)):
        node = margins.find(qn("w:" + name))
        if node is None:
            node = OxmlElement("w:" + name)
            margins.append(node)
        node.set(qn("w:w"), str(value))
        node.set(qn("w:type"), "dxa")


def set_cell_width(cell, width_dxa):
    properties = cell._tc.get_or_add_tcPr()
    width = properties.find(qn("w:tcW"))
    if width is None:
        width = OxmlElement("w:tcW")
        properties.append(width)
    width.set(qn("w:w"), str(width_dxa))
    width.set(qn("w:type"), "dxa")


def set_table_borders(table, color="C7D0D9", size="6"):
    properties = table._tbl.tblPr
    borders = properties.first_child_found_in("w:tblBorders")
    if borders is None:
        borders = OxmlElement("w:tblBorders")
        properties.append(borders)
    for edge in ("top", "left", "bottom", "right", "insideH", "insideV"):
        tag = "w:" + edge
        element = borders.find(qn(tag))
        if element is None:
            element = OxmlElement(tag)
            borders.append(element)
        element.set(qn("w:val"), "single")
        element.set(qn("w:sz"), size)
        element.set(qn("w:space"), "0")
        element.set(qn("w:color"), color)


def set_table_layout(table, widths):
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    tbl_pr = table._tbl.tblPr
    layout = tbl_pr.first_child_found_in("w:tblLayout")
    if layout is None:
        layout = OxmlElement("w:tblLayout")
        tbl_pr.append(layout)
    layout.set(qn("w:type"), "fixed")
    grid = table._tbl.tblGrid
    for child in list(grid):
        grid.remove(child)
    for width in widths:
        grid_col = OxmlElement("w:gridCol")
        grid_col.set(qn("w:w"), str(width))
        grid.append(grid_col)
    for row in table.rows:
        for index, cell in enumerate(row.cells):
            set_cell_width(cell, widths[index])
            set_cell_margins(cell)
            cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER


def repeat_table_header(row):
    properties = row._tr.get_or_add_trPr()
    header = OxmlElement("w:tblHeader")
    header.set(qn("w:val"), "true")
    properties.append(header)


def set_run_font(run, size=10.5, bold=False, color=INK):
    run.font.name = FONT
    run._element.get_or_add_rPr().rFonts.set(qn("w:eastAsia"), FONT)
    run._element.get_or_add_rPr().rFonts.set(qn("w:ascii"), FONT)
    run._element.get_or_add_rPr().rFonts.set(qn("w:hAnsi"), FONT)
    run.font.size = Pt(size)
    run.bold = bold
    run.font.color.rgb = RGBColor.from_string(color)


def style_paragraph(paragraph, before=0, after=6, line=1.25, alignment=None):
    fmt = paragraph.paragraph_format
    fmt.space_before = Pt(before)
    fmt.space_after = Pt(after)
    fmt.line_spacing = line
    if alignment is not None:
        paragraph.alignment = alignment


def add_text(paragraph, text, size=10.5, bold=False, color=INK):
    run = paragraph.add_run(text)
    set_run_font(run, size=size, bold=bold, color=color)
    return run


def add_body(doc, text, after=6):
    paragraph = doc.add_paragraph()
    style_paragraph(paragraph, after=after)
    add_text(paragraph, text)
    return paragraph


def add_bullet(doc, text):
    paragraph = doc.add_paragraph(style="List Bullet")
    paragraph.paragraph_format.left_indent = Cm(0.95)
    paragraph.paragraph_format.first_line_indent = Cm(-0.48)
    style_paragraph(paragraph, after=4)
    add_text(paragraph, text)
    return paragraph


def restart_numbering(doc, paragraph):
    numbering = doc.part.numbering_part.element
    existing_ids = []
    for element in numbering.findall(qn("w:num")):
        value = element.get(qn("w:numId"))
        if value is not None:
            existing_ids.append(int(value))
    new_num_id = max(existing_ids or [0]) + 1
    abstract_id = "7"
    style = doc.styles["List Number"]
    style_ppr = style._element.pPr
    style_num_pr = style_ppr.find(qn("w:numPr")) if style_ppr is not None else None
    if style_num_pr is not None:
        style_num_id = style_num_pr.find(qn("w:numId"))
        if style_num_id is not None:
            style_num = style_num_id.get(qn("w:val"))
            for element in numbering.findall(qn("w:num")):
                if element.get(qn("w:numId")) == style_num:
                    abstract = element.find(qn("w:abstractNumId"))
                    if abstract is not None:
                        abstract_id = abstract.get(qn("w:val"))
                    break
    new_num = OxmlElement("w:num")
    new_num.set(qn("w:numId"), str(new_num_id))
    abstract = OxmlElement("w:abstractNumId")
    abstract.set(qn("w:val"), abstract_id)
    new_num.append(abstract)
    level_override = OxmlElement("w:lvlOverride")
    level_override.set(qn("w:ilvl"), "0")
    start_override = OxmlElement("w:startOverride")
    start_override.set(qn("w:val"), "1")
    level_override.append(start_override)
    new_num.append(level_override)
    numbering.append(new_num)
    ppr = paragraph._p.get_or_add_pPr()
    num_pr = ppr.find(qn("w:numPr"))
    if num_pr is None:
        num_pr = OxmlElement("w:numPr")
        ppr.append(num_pr)
    ilvl = OxmlElement("w:ilvl")
    ilvl.set(qn("w:val"), "0")
    num_id = OxmlElement("w:numId")
    num_id.set(qn("w:val"), str(new_num_id))
    num_pr.append(ilvl)
    num_pr.append(num_id)
    return new_num_id


def add_number(doc, text, restart=False):
    paragraph = doc.add_paragraph(style="List Number")
    if restart:
        doc._active_num_id = restart_numbering(doc, paragraph)
    elif hasattr(doc, "_active_num_id"):
        ppr = paragraph._p.get_or_add_pPr()
        num_pr = ppr.find(qn("w:numPr"))
        if num_pr is None:
            num_pr = OxmlElement("w:numPr")
            ppr.append(num_pr)
        ilvl = OxmlElement("w:ilvl")
        ilvl.set(qn("w:val"), "0")
        num_id = OxmlElement("w:numId")
        num_id.set(qn("w:val"), str(doc._active_num_id))
        num_pr.append(ilvl)
        num_pr.append(num_id)
    paragraph.paragraph_format.left_indent = Cm(0.95)
    paragraph.paragraph_format.first_line_indent = Cm(-0.48)
    style_paragraph(paragraph, after=4)
    add_text(paragraph, text)
    return paragraph


def add_heading(doc, text, level=1):
    paragraph = doc.add_paragraph(style="Heading %d" % level)
    add_text(paragraph, text, size={1: 16, 2: 13, 3: 11.5}[level], bold=True,
             color=BLUE if level < 3 else "315D7A")
    return paragraph


def add_callout(doc, label, text, fill=LIGHT_BLUE):
    table = doc.add_table(rows=1, cols=1)
    set_table_layout(table, [9360])
    set_table_borders(table, color="B7C8D8", size="8")
    cell = table.cell(0, 0)
    set_cell_shading(cell, fill)
    paragraph = cell.paragraphs[0]
    style_paragraph(paragraph, before=0, after=0, line=1.2)
    add_text(paragraph, label + "  ", size=10.5, bold=True, color=BLUE if fill == LIGHT_BLUE else ORANGE)
    add_text(paragraph, text, size=10.5)
    doc.add_paragraph().paragraph_format.space_after = Pt(1)


def add_table(doc, headers, rows, widths):
    table = doc.add_table(rows=1, cols=len(headers))
    set_table_layout(table, widths)
    set_table_borders(table)
    repeat_table_header(table.rows[0])
    for index, header in enumerate(headers):
        cell = table.rows[0].cells[index]
        set_cell_shading(cell, LIGHT_BLUE)
        p = cell.paragraphs[0]
        style_paragraph(p, after=0, line=1.1)
        add_text(p, header, size=9.5, bold=True, color=BLUE)
    for row_index, row in enumerate(rows):
        cells = table.add_row().cells
        for index, value in enumerate(row):
            if row_index % 2 == 1:
                set_cell_shading(cells[index], "FAFBFC")
            p = cells[index].paragraphs[0]
            style_paragraph(p, after=0, line=1.1)
            add_text(p, str(value), size=9.2)
    doc.add_paragraph().paragraph_format.space_after = Pt(1)
    return table


def add_page_number(paragraph):
    run = paragraph.add_run()
    set_run_font(run, size=9, color=MUTED)
    field_begin = OxmlElement("w:fldChar")
    field_begin.set(qn("w:fldCharType"), "begin")
    instruction = OxmlElement("w:instrText")
    instruction.set(qn("xml:space"), "preserve")
    instruction.text = " PAGE "
    field_end = OxmlElement("w:fldChar")
    field_end.set(qn("w:fldCharType"), "end")
    run._r.append(field_begin)
    run._r.append(instruction)
    run._r.append(field_end)


def configure_styles(doc):
    normal = doc.styles["Normal"]
    normal.font.name = FONT
    normal._element.rPr.rFonts.set(qn("w:eastAsia"), FONT)
    normal.font.size = Pt(10.5)
    normal.font.color.rgb = RGBColor.from_string(INK)
    normal.paragraph_format.space_after = Pt(6)
    normal.paragraph_format.line_spacing = 1.25
    for level, size, before, after in ((1, 16, 18, 10), (2, 13, 14, 7), (3, 11.5, 10, 5)):
        style = doc.styles["Heading %d" % level]
        style.font.name = FONT
        style._element.rPr.rFonts.set(qn("w:eastAsia"), FONT)
        style.font.size = Pt(size)
        style.font.bold = True
        style.font.color.rgb = RGBColor.from_string(BLUE if level < 3 else "315D7A")
        style.paragraph_format.space_before = Pt(before)
        style.paragraph_format.space_after = Pt(after)
        style.paragraph_format.line_spacing = 1.15
    for name in ("List Bullet", "List Number"):
        style = doc.styles[name]
        style.font.name = FONT
        style._element.rPr.rFonts.set(qn("w:eastAsia"), FONT)
        style.font.size = Pt(10.5)


def build():
    doc = Document()
    configure_styles(doc)
    section = doc.sections[0]
    section.page_width = Cm(21)
    section.page_height = Cm(29.7)
    section.top_margin = Cm(1.7)
    section.bottom_margin = Cm(1.6)
    section.left_margin = Cm(1.8)
    section.right_margin = Cm(1.8)
    section.header_distance = Cm(0.8)
    section.footer_distance = Cm(0.8)

    header = section.header.paragraphs[0]
    header.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    style_paragraph(header, after=0, line=1.0)
    add_text(header, "浩辰 CAD 图纸库插件  |  v0.12", size=8.5, color=MUTED)
    footer = section.footer.paragraphs[0]
    footer.alignment = WD_ALIGN_PARAGRAPH.CENTER
    style_paragraph(footer, after=0, line=1.0)
    add_text(footer, "浩辰 CAD 2024 64 位  ·  使用说明  ·  第 ", size=8.5, color=MUTED)
    add_page_number(footer)
    add_text(footer, " 页", size=8.5, color=MUTED)

    title = doc.add_paragraph()
    title.alignment = WD_ALIGN_PARAGRAPH.CENTER
    style_paragraph(title, before=0, after=8, line=1.0)
    add_text(title, "浩辰 CAD 图纸库插件", size=25, bold=True, color=BLUE)
    subtitle = doc.add_paragraph()
    subtitle.alignment = WD_ALIGN_PARAGRAPH.CENTER
    style_paragraph(subtitle, after=20, line=1.0)
    add_text(subtitle, "软件使用说明", size=17, color="315D7A")
    meta = doc.add_table(rows=4, cols=2)
    set_table_layout(meta, [2400, 6960])
    set_table_borders(meta, color="D5DEE7")
    meta_values = [
        ("适用版本", "浩辰 CAD 2024 64 位"),
        ("插件版本", "v0.12"),
        ("主要功能", "图纸库管理、批量插入、CAD 辅助工具、Excel 表格导入"),
        ("加载方式", "浩辰 CAD 命令 NETLOAD"),
    ]
    for row, (label, value) in zip(meta.rows, meta_values):
        set_cell_shading(row.cells[0], LIGHT_BLUE)
        add_text(row.cells[0].paragraphs[0], label, size=10, bold=True, color=BLUE)
        add_text(row.cells[1].paragraphs[0], value, size=10)
    doc.add_paragraph().paragraph_format.space_after = Pt(16)
    add_callout(doc, "使用提示", "本插件面向浩辰 CAD 2024 64 位版。首次加载或更换版本后，请完全退出并重新启动浩辰 CAD，再执行 NETLOAD。", fill=LIGHT_BLUE)
    toc = add_heading(doc, "内容导航", 1)
    for item in [
        "1  安装、加载与首次设置",
        "2  图纸库面板",
        "3  辅助工具",
        "4  Excel 表格导入",
        "5  命令速查",
        "6  常见问题与注意事项",
    ]:
        add_bullet(doc, item)
    doc.add_page_break()

    add_heading(doc, "1  安装、加载与首次设置", 1)
    add_heading(doc, "1.1 安装文件", 2)
    add_body(doc, "从发布包中取得 GstarCadDrawingLibrary.dll。建议将 DLL 放在固定目录，例如 E:\\软件开发\\浩辰CAD图纸库插件\\outputs\\GstarCadDrawingLibrary-v0.12，避免后续移动文件导致浩辰 CAD 找不到插件。")
    add_heading(doc, "1.2 使用 NETLOAD 加载", 2)
    items = [
        "启动浩辰 CAD 2024 64 位版，并打开任意图纸。",
        "在命令行输入 FILEDIA，回车后输入 1，确保文件对话框正常显示。",
        "输入 NETLOAD，选择 GstarCadDrawingLibrary.dll。",
        "看到命令行提示“浩辰图纸库已加载”后，输入 DLIB 打开插件面板。",
    ]
    for index, item in enumerate(items):
        add_number(doc, item, restart=index == 0)
    add_callout(doc, "重要", "NETLOAD 的文件选择窗口出现时，只需要选择 DLL；DLIB 是加载完成后执行的命令，不能在 DLL 文件名提示处输入。", fill="FFF7E6")
    add_heading(doc, "1.3 首次设置图库", 2)
    add_body(doc, "插件首次运行会在“文档”目录创建 GstarCAD 图纸库。图库是独立于插件程序的文件夹，后续增加或整理 DWG 不需要重新编译插件。")
    add_body(doc, "如果需要使用其他位置，在面板中点击“设置根目录”，选择一个已有文件夹或新建文件夹。推荐使用不含权限限制、便于备份的本地目录。")

    add_heading(doc, "2  图纸库面板", 1)
    add_heading(doc, "2.1 图库结构", 2)
    add_body(doc, "图库使用文件夹表示分类，DWG 文件就是图纸条目。分类可以按专业、楼层、设备类型或项目阶段组织。与 DWG 同名的 PNG、JPG、JPEG 或 BMP 会优先作为预览图。")
    add_table(doc, ["目录", "用途"], [
        ("建筑\\门窗\\单扇门.dwg", "图纸文件，双击或点击插入"),
        ("建筑\\门窗\\单扇门.png", "同名预览图，可由使用者自行替换"),
        ("电气\\灯具\\吸顶灯.dwg", "另一分类下的图纸文件"),
    ], [3000, 6360])
    add_heading(doc, "2.2 批量添加图纸", 2)
    items = [
        "在图库面板中选择目标分类，点击“批量添加”。",
        "在文件选择窗口中使用 Ctrl 逐张选择、Shift 连续选择，或直接框选多张 DWG。",
        "也可以从资源管理器一次拖入多张 DWG 到图库面板。",
        "遇到同名文件时，插件会集中询问一次，可选择全部覆盖或全部跳过。",
    ]
    for index, item in enumerate(items):
        add_number(doc, item, restart=index == 0)
    add_heading(doc, "2.3 多选、批量插入与维护", 2)
    add_table(doc, ["操作", "使用方法"], [
        ("多选图纸", "按住 Ctrl 逐张选择，按住 Shift 选择连续范围"),
        ("批量插入", "多选后点击“插入”，按顺序在图纸中指定每张图的插入点"),
        ("批量移动", "多选后点击“移动”，选择目标分类"),
        ("批量删除", "多选后点击“删除”，确认后移除图库记录及文件"),
        ("改名", "选中单张图纸后点击“改名”，同名预览图会同步处理"),
        ("刷新", "图库文件夹发生变化后点击“刷新”重新扫描"),
    ], [2600, 6760])
    add_heading(doc, "2.4 插入与最近使用", 2)
    add_body(doc, "双击图纸或点击“插入”后，浩辰 CAD 会要求指定插入点。多选批量插入按当前列表顺序依次执行。插件会保存最近使用的 20 张图纸，便于重复调用。")
    add_callout(doc, "空白图库", "当前发布版本默认不包含预置 DWG。使用者可从桌面或项目文件夹批量添加自己的图纸；“清空”只会切换到新的空图库并清除最近记录，不会删除原图库目录。", fill="FFF7E6")

    add_heading(doc, "3  辅助工具", 1)
    add_body(doc, "打开 DLIB 后切换到“辅助工具”页签。按钮会自动发送对应命令，也可以直接在 CAD 命令行输入命令名。工具作用于当前打开的图纸，执行前请确认当前图纸和选择对象。")
    add_heading(doc, "3.1 快速选择与图层", 2)
    add_table(doc, ["分组", "按钮 / 命令", "说明"], [
        ("快速选择", "按图层 / 按块名 / 按颜色 / 按类型", "选择与指定对象属性相同的对象"),
        ("图层", "隔离 / 恢复", "临时只显示指定对象所在图层，再恢复原状态"),
        ("图层", "冻结 / 锁定 / 关闭层", "按指定对象所在图层执行对应操作"),
        ("图层", "全部打开 / 全部解冻 / 全部解锁", "恢复当前图纸本地图层的可见和可编辑状态"),
        ("图层", "对象移层 / 图层互换 / 设当前层", "按样板对象移动、交换或设定图层"),
    ], [1700, 2900, 4760])
    add_heading(doc, "3.2 文字工具", 2)
    add_table(doc, ["命令", "用途"], [
        ("DLTEXTPREFIX / DLTEXTSUFFIX", "给所选单行或多行文字添加前缀或后缀"),
        ("DLTEXTHEIGHT / DLTEXTWIDTH", "统一修改文字高度或单行文字宽度系数"),
        ("DLTEXTSWAP", "按起始位置和长度互换同一文字中的两个等长字符组"),
        ("DLTEXTSWAPCONTENT", "互换两个文字对象的内容，保留各自位置和样式"),
        ("DLTEXTSWAPPLACE", "互换两个文字对象的位置，保留各自内容和样式"),
        ("DLTEXTNUMBER", "按从上到下、从左到右的顺序生成递增编号"),
    ], [3200, 6160])
    add_callout(doc, "字符互换示例", "文字 AB-1234 输入位置 1、4、长度 2 后，结果为 12-AB34。带格式控制码的多行文字会跳过，以避免破坏原有格式。")
    add_heading(doc, "3.3 统计与图块", 2)
    add_body(doc, "“按颜色统计”选择一个样板对象后，自动统计当前空间中颜色属性相同的对象数量及其中曲线的总长度。“按块统计”选择一个块参照后，自动统计全部同名块，并按照每个块实例的实际缩放汇总块内及嵌套块曲线长度。统计完成后会自动选中命中的对象，便于核对。")
    add_table(doc, ["分组", "命令", "用途"], [
        ("统计", "DLBLOCKCOUNT", "统计所选块参照数量"),
        ("统计", "DLLENGTHSUM / DLAREASUM", "统计曲线总长度或封闭对象、面域、填充的总面积"),
        ("统计", "DLCOLORSTAT", "按样板颜色统计同色对象数量和曲线总长度"),
        ("统计", "DLBLOCKSTAT", "按样板块统计同名块数量和块内曲线实际总长度"),
        ("统计", "DLTEXTSUM", "提取所选文字中的数字并求和"),
        ("图块", "DLBLOCKCREATE / DLBLOCKRENAME", "快速建块或修改块定义名称"),
        ("图块", "DLBLOCKREPLACE", "替换当前空间同名块并保留同名属性值"),
        ("图块", "DLBLOCKSCALE / DLBLOCKROTATE", "批量缩放或按增量角度旋转块参照"),
        ("图块", "DLBLOCKZERO / DLBLOCKCOLOR", "修改块定义内实体的图层或颜色"),
        ("图块", "DLBLOCKBRUSH", "复制块参照的比例、角度、图层和颜色"),
    ], [1700, 3000, 4660])
    add_callout(doc, "注意", "“置零层”和“块内改色”会修改块定义，因此会同时影响该块的全部实例；图层互换只处理当前空间，不修改块定义内部实体。", fill="FFF7E6")

    add_heading(doc, "4  Excel 表格导入", 1)
    add_heading(doc, "4.1 从文件导入：DLEXCEL", 2)
    items = [
        "点击“Excel 插入”，或在命令行输入 DLEXCEL。",
        "选择 .xlsx、.xls 或 .csv 文件。",
        "多工作表文件中选择需要的工作表。",
        "指定表格左上角插入点，输入文字高度；直接回车使用默认值 2.5。",
        "插件生成可编辑的浩辰 CAD 原生 Table，源文件不会被修改。",
    ]
    for index, item in enumerate(items):
        add_number(doc, item, restart=index == 0)
    add_heading(doc, "4.2 从剪贴板直接粘贴：DLEXCELPASTE", 2)
    items = [
        "在 Excel 中选中需要的单元格，按 Ctrl+C。",
        "回到浩辰 CAD，点击“粘贴 Excel”，或输入 DLEXCELPASTE。",
        "指定表格左上角插入点和文字高度。",
        "插件读取剪贴板内容并生成原生 CAD 表格。",
    ]
    for index, item in enumerate(items):
        add_number(doc, item, restart=index == 0)
    add_table(doc, ["项目", "说明"], [
        ("支持内容", "中文、空单元格、单元格内换行、制表符、双引号转义"),
        ("最大区域", "单次最多 50000 个单元格"),
        ("表格结果", "浩辰 CAD 原生 Table，可继续编辑"),
        ("常见原因", "剪贴板为空、被其他程序占用或复制区域过大"),
    ], [2400, 6960])
    add_callout(doc, "推荐", "如果只是临时插入一小块数据，优先使用 DLEXCELPASTE；如果需要选择工作表或反复导入固定文件，使用 DLEXCEL。", fill=LIGHT_BLUE)

    add_heading(doc, "5  命令速查", 1)
    add_table(doc, ["模块", "命令", "作用"], [
        ("图库", "DLIB / DLREFRESH / DLSETROOT", "打开面板、刷新图库、设置根目录"),
        ("图库", "DLINSERT", "从文件选择窗口直接插入 DWG"),
        ("诊断", "DLSELFTEST", "运行面板与浩辰 CAD 宿主连接诊断"),
        ("选择", "DLSELLAYER / DLSELBLOCK / DLSELCOLOR / DLSELTYPE", "按图层、块名、颜色、实体类型快速选择"),
        ("Excel", "DLEXCEL / DLEXCELPASTE", "从文件或剪贴板导入原生 CAD 表格"),
        ("文字", "DLTEXTPREFIX / DLTEXTSUFFIX / DLTEXTSWAP / DLTEXTNUMBER", "文字批处理和编号"),
        ("图层", "DLLAYERISOLATE / DLLAYERRESTORE / DLLAYERMOVE / DLLAYERSWAP", "图层隔离、恢复、移动、互换"),
        ("统计", "DLCOLORSTAT / DLBLOCKSTAT", "按颜色或块自动统计数量和曲线总长度"),
        ("统计", "DLBLOCKCOUNT / DLLENGTHSUM / DLAREASUM / DLTEXTSUM", "选择对象后统计数量、长度、面积或文字数字"),
        ("图块", "DLBLOCKCREATE / DLBLOCKREPLACE / DLBLOCKBRUSH", "建块、替换、属性刷"),
    ], [1700, 4100, 3560])

    add_heading(doc, "6  常见问题与注意事项", 1)
    add_table(doc, ["现象", "处理方法"], [
        ("输入 DLIB 无反应", "确认 DLL 已通过 NETLOAD 成功加载；查看命令行是否出现“浩辰图纸库已加载”。"),
        ("NETLOAD 找不到 DLL", "选择发布包中的 GstarCadDrawingLibrary.dll，不要选择源码压缩包或旧版本目录。"),
        ("更新 DLL 后仍是旧界面", "完全退出所有浩辰 CAD 窗口并重新启动，再次 NETLOAD。浩辰 CAD 当前进程不会卸载旧程序集。"),
        ("图库没有图纸", "确认当前根目录正确；使用“批量添加”从桌面或项目文件夹选择 DWG，再点击刷新。"),
        ("Excel 粘贴失败", "重新在 Excel 中 Ctrl+C，确认剪贴板有内容；关闭可能占用剪贴板的程序后重试。"),
        ("表格太大", "缩小 Excel 复制范围或分批导入，单次上限为 50000 个单元格。"),
        ("插入后看不到图纸", "检查当前图层是否关闭或冻结，并确认插入点位于当前视图范围内。"),
    ], [3200, 6160])
    add_heading(doc, "6.1 数据与安全说明", 2)
    for item in [
        "图库文件与插件程序分离，迁移时可直接复制图库根目录。",
        "“清空”功能不会删除原图库目录和原 DWG 文件，只会切换到新的空图库并清除最近使用记录。",
        "DLEXCEL 和 DLEXCELPASTE 只读取数据，不修改源 Excel 文件。",
        "在执行删除图纸、修改块定义或批量图层操作前，建议先保存当前 DWG。",
        "本说明对应 v0.12；后续版本若增加命令，以发布包内 README 为准。",
    ]:
        add_bullet(doc, item)
    doc.save(OUT)
    print(OUT)


if __name__ == "__main__":
    build()
