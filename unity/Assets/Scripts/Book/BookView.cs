namespace BakAgain.Book {
    using BakAgain.Graphics;
    using BakAgain.UI;
    using System.Collections.Generic;
    using System.Linq;
    using GameData.Resources.Book;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    /// <summary>
    /// The BOK book surface. An <see cref="BakAgain.UI.Navigation.IScreen"/> — the ChapterScenesPlayer
    /// pushes it over the cutscene screen for a book part; the presenter's own Show/Hide within that
    /// lifetime remain direct canvas toggles.
    /// </summary>
    public class BookView : MonoBehaviour, BakAgain.UI.Navigation.IScreen {
        [SerializeField]
        private Canvas bookCanvas;

        [SerializeField]
        private RawImage backgroundImage;

        [SerializeField]
        private CanvasScaler canvasScaler;

        [SerializeField]
        private RectTransform contentRoot;

        private readonly List<GameObject> _pageObjects = new();

        // Background's square-pixel size (BOOK.SCX extracts to 1280x960 = 4:3). Drives the page
        // aspect and the book-pixel -> screen scaling. A modded background's sidecar gives its size.
        private float _backgroundWidth = Canonical.BookWidth;
        private float _backgroundHeight = Canonical.BookHeight;

        // BOK layout coordinates, the word-wrap math (BakFontData advances), and the background /
        // book images all live in the canonical 1280x960 book space (the original 640x350 EGA frame
        // scaled x2 horizontal / x96-over-35 vertical by the extractor — square pixels at 4:3).
        // At render time the page is pillar/letter-boxed to that aspect inside the canvas, and these
        // constants map canonical book px into the resulting on-screen area (independent of
        // screen/canvas size). Canonical is square-pixel, so sx == sy when the background is 4:3.
        private const float BookSpaceWidth = Canonical.BookWidth;
        private const float BookSpaceHeight = Canonical.BookHeight;

        /// <summary>Two EGA rows in book space (x96/35): the original's `bottom - 1 &lt;= y_bot` margin.</summary>
        private const float LineFitSlack = 2f * 96f / 35f;

        // The book font's em in canonical book px: the runtime TTF's em is the cell height plus one
        // (FntTrueType), and one font pixel must be the wrap's x2 advance (BakFontData), or every line
        // draws narrower than the wrap planned and justification has to spread the difference.
        // Was a flat 30 (15 rows x2), which drew BOOK.FNT's 16-row em at 1.875 px a pixel: 6% short (TASK-1272).
        private static float BookFontEmHeight =>
            GameFonts.BookFont is { } font ? (font.Height + 1) * (float)font.PixelWidth : 32f;

        /// <summary>The original's cap on what one space is widened by, 10 EGA px (bookText_computeJustifySpacing @0x4cd12), x2.</summary>
        private const float MaxSpaceExtra = 20f;

        /// <summary>
        /// Spread a left-set line to <paramref name="width"/> the way the original does
        /// (<c>bookText_computeJustifySpacing</c>, @0x4cd12): the slack goes into the spaces,
        /// at most <paramref name="maxSpaceExtra"/> each, and only what is left into the letters.
        /// TMP's own TopFlush split it 40/60 between words and letters on every line, which
        /// letter-spaced the whole book and opened the word gaps (TASK-1272).
        /// </summary>
        /// <remarks>TMP's width is linear in each spacing, so one measurement per spacing gives the
        /// exact rate; no assumption about TMP's spacing unit.</remarks>
        private static void JustifyLikeTheOriginal(TextMeshProUGUI tmp, string line, float width, float maxSpaceExtra) {
            string text = line?.TrimEnd() ?? string.Empty;
            int spaces = 0;
            foreach (char c in text) {
                if (c == ' ') {
                    spaces++;
                }
            }
            float natural = Measure(tmp);
            float slack = width - natural;
            if (slack <= 0f) {
                return;
            }
            const float probe = 100f;
            float perWordUnit = 0f;
            if (spaces > 0) {
                tmp.wordSpacing = probe;
                perWordUnit = (Measure(tmp) - natural) / probe;
            }
            tmp.wordSpacing = 0f;
            tmp.characterSpacing = probe;
            float perCharUnit = (Measure(tmp) - natural) / probe;
            tmp.characterSpacing = 0f;

            float toSpaces = Mathf.Min(slack, maxSpaceExtra * spaces);
            if (perWordUnit > 0f) {
                tmp.wordSpacing = toSpaces / perWordUnit;
            } else {
                toSpaces = 0f;
            }
            float rest = slack - toSpaces;
            if (rest > 0.5f && perCharUnit > 0f) {
                tmp.characterSpacing = rest / perCharUnit;
            }
        }

        private static float Measure(TextMeshProUGUI tmp) =>
            tmp.GetPreferredValues(tmp.text, float.PositiveInfinity, float.PositiveInfinity).x;

        // No vertical stretch on the text (TASK-765): BOOK.FNT declares its EGA pixels' shape
        // (2 x 96/35 canonical units) and is built at it, so glyphs come out the original's height
        // with the font sized on the horizontal factor alone.

        public void SetBackground(Sprite background) {
            // The size it is drawn at, not its pixels: a mod's sharper page shrank the pictures on it.
            _backgroundWidth = background.DisplayWidth();
            _backgroundHeight = background.DisplayHeight();
            backgroundImage.texture = background.texture;
            // Per page, though both BOOK_EVEN and BOOK_ODD are bound on the left (the odd one is
            // mirrored top to bottom). The facing page is this one, so their tops and bottoms line up.
            // Tears stay black: the cutscene that opened the book lies beneath.
            BookSpreadBackdrop.Show(backgroundImage, background.texture, facingPage: background.texture);
        }

        // Pillar/letter-boxes the page to the background's aspect inside the canvas and sizes both the
        // background and the content area to that centered rect, so the content overlays the background
        // exactly. The canvas is ConstantPhysicalSize (its local size tracks the screen and its
        // referenceResolution is ignored), so fitting here is what keeps the page at the correct aspect
        // and makes book-pixel positioning independent of screen/canvas size.
        // Returns the on-screen page size and the texture->screen scale used to size book images.
        private (float width, float height, float displayScale) FitPageToCanvas() {
            var canvasRect = ((RectTransform)bookCanvas.transform).rect;
            float canvasWidth = canvasRect.width;
            float canvasHeight = canvasRect.height;
            float aspect = _backgroundWidth / _backgroundHeight;

            float width, height;
            if (canvasWidth / canvasHeight > aspect) {
                height = canvasHeight;
                width = canvasHeight * aspect;
            } else {
                width = canvasWidth;
                height = canvasWidth / aspect;
            }

            CenterRect(backgroundImage.rectTransform, width, height);
            CenterRect(contentRoot, width, height);

            return (width, height, width / _backgroundWidth);
        }

        private static void CenterRect(RectTransform rt, float width, float height) {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = Vector2.zero;
        }

        /// <summary>
        /// Renders a page using layout from <paramref name="page"/> (images, reserved areas, page number)
        /// and text from <paramref name="allParagraphs"/> starting at <paramref name="startParagraph"/>.
        /// When <paramref name="startLineOffset"/> is &gt; 0, the first paragraph is a continuation
        /// and rendering starts from that line (no indent, no inter-paragraph spacing).
        /// Returns (paragraphIndex, lineOffset) for the next page's continuation point.
        /// </summary>
        public (int paragraphIndex, int lineOffset) ShowPage(Page page, Sprite[] bookSprites, Color[] palette,
                            IReadOnlyList<Paragraph> allParagraphs, int startParagraph, int startLineOffset = 0) {
            ClearPage();

            // Pillar/letter-box the page and size the content area to overlay the background exactly.
            (float pageWidth, float pageHeight, float displayScale) = FitPageToCanvas();

            // Map canonical book-px (1280x960) coordinates into the on-screen page area.
            float sx = pageWidth / BookSpaceWidth;
            float sy = pageHeight / BookSpaceHeight;

            // Render images. Sprites are already EGA-corrected (square pixels at the background's
            // scale), so their display size times displayScale gives the correct on-screen
            // size; positions use the same book->screen scaling as the text.
            foreach (BookImage bookImage in page.Images) {
                if (bookImage.ImageNumber < 0 || bookImage.ImageNumber >= bookSprites.Length)
                    continue;

                var imgGo = new GameObject($"BookImage_{bookImage.ImageNumber}");
                imgGo.transform.SetParent(contentRoot, false);

                var img = imgGo.AddComponent<Image>();
                img.sprite = bookSprites[bookImage.ImageNumber];

                var rt = imgGo.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.up;
                rt.anchorMax = Vector2.up;
                rt.pivot = Vector2.up;
                float imgWidth = img.sprite.DisplayWidth() * displayScale;
                float imgHeight = img.sprite.DisplayHeight() * displayScale;
                rt.sizeDelta = new Vector2(imgWidth, imgHeight);

                // Apply mirroring — adjust position to keep the image in the same bounding box
                float posX = bookImage.X * sx;
                float posY = -bookImage.Y * sy;
                var scale = rt.localScale;
                if ((bookImage.Mirroring & Mirroring.Horizontal) != 0) {
                    scale.x = -1;
                    posX += imgWidth;
                }
                if ((bookImage.Mirroring & Mirroring.Vertical) != 0) {
                    scale.y = -1;
                    posY -= imgHeight;
                }
                rt.anchoredPosition = new Vector2(posX, posY);
                rt.localScale = scale;

                _pageObjects.Add(imgGo);
            }

            // Create a clipping container for the page text area
            var clipGo = new GameObject("PageClip");
            clipGo.transform.SetParent(contentRoot, false);
            var clipRt = clipGo.AddComponent<RectTransform>();
            clipRt.anchorMin = Vector2.up;
            clipRt.anchorMax = Vector2.up;
            clipRt.pivot = Vector2.up;
            clipRt.anchoredPosition = new Vector2(page.XOffset * sx, -page.YOffset * sy);
            clipRt.sizeDelta = new Vector2(page.Width * sx, page.Height * sy);
            clipGo.AddComponent<RectMask2D>();
            _pageObjects.Add(clipGo);

            // Render paragraphs — flow from allParagraphs[startParagraph] until page is full
            // From RE: paragraph.Width = right margin, paragraph.WordSpacing = inter-paragraph Y gap
            // Reserved area fields: X=leftX, Y=topY, Width=rightX, Height=bottomY (screen coords!)
            float cursorY = 0;
            int paragraphIndex = startParagraph;
            int currentLineOffset = startLineOffset;

            // Render page number (from RE: bok_drawPageNumber at 0x4d3fb). Defined as a local function
            // so it runs at every exit point — the page number must appear even when the page fills up
            // and the loop returns early to continue on the next page.
            // Uses Roman numerals, black, font index 1. Odd pages right-aligned, even pages left-aligned,
            // at book-space Y = pageHeight - 52 canonical px (the original's 19 EGA px x96/35).
            void RenderPageNumber() {
                if (!page.ShowPageNumber)
                    return;

                var numGo = new GameObject("PageNumber");
                numGo.transform.SetParent(contentRoot, false);

                var tmp = numGo.AddComponent<TextMeshProUGUI>();
                // The DISPLAY number, not the page's index in the file: bok_drawPageNumber
                // prints page->wDisplayNumber (bok_drawPageNumber @0x4d3fb), so C92's first page is 456, not 3.
                tmp.text = GameData.Resources.Book.BookPageNumeral.For(page.PageDisplayNumber);
                tmp.fontSize = BookFontEmHeight * sx;
                tmp.color = Color.black;
                tmp.textWrappingMode = TextWrappingModes.NoWrap;
                tmp.overflowMode = TextOverflowModes.Overflow;
                if (GameFonts.Book != null)
                    tmp.font = GameFonts.Book; // Original game uses selectBokFont(1): BOOK.FNT

                bool isOddPage = (page.PageDisplayNumber % 2) != 0;
                // displayText takes the TOP of the text at y = height - 19 (bok_drawPageNumber @0x4d3fb);
                // anchoring the bottom there put the numeral one text height high (TASK-767).
                tmp.alignment = isOddPage
                    ? TextAlignmentOptions.TopRight
                    : TextAlignmentOptions.TopLeft;

                var rt = numGo.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.up;
                rt.anchorMax = Vector2.up;

                float pageNumY = -(BookSpaceHeight - 52f) * sy; // 19 EGA px ×96/35

                if (isOddPage) {
                    rt.pivot = new Vector2(1f, 1f);
                    // 2 EGA px right inset ×2 canonical.
                    rt.anchoredPosition = new Vector2((page.XOffset + page.Width - 4) * sx, pageNumY);
                } else {
                    rt.pivot = new Vector2(0f, 1f);
                    rt.anchoredPosition = new Vector2(page.XOffset * sx, pageNumY);
                }
                rt.sizeDelta = new Vector2(400 * sx, 82 * sy); // 200×30 EGA px scaled

                _pageObjects.Add(numGo);
            }

            while (paragraphIndex < allParagraphs.Count) {
                var paragraph = allParagraphs[paragraphIndex];
                bool isContinuation = (currentLineOffset > 0);

                // From RE (sub_ovr148_51F): y += wordSpacing + yOffset before each paragraph
                // Skip inter-paragraph spacing for continuations (already applied on previous page)
                float nextCursorY = isContinuation
                    ? cursorY
                    : cursorY + paragraph.InterParagraphSpacing + paragraph.YOffset;

                // Determine font index for this paragraph
                int fontIndex = 0;
                if (paragraph.TextSegments.Count > 0)
                    fontIndex = paragraph.TextSegments[0].Font;

                // Compute base left offset (reserved areas handled per-line at render time)
                float leftOffset = paragraph.XOffset;
                float rightMargin = paragraph.Width;

                // Pre-wrap text using original game's word-wrap algorithm (sub_ovr148_51F)
                // This ensures line breaks match the DOS original exactly.
                int baseWidth = (int)(page.Width - leftOffset - rightMargin);
                int firstLineWidth = baseWidth - paragraph.StartIndent;

                // A continuation resumes at a CHARACTER and lays out only the rest — see BookResume.
                int startChar = isContinuation ? currentLineOffset : 0;
                IReadOnlyList<TextSegment> segments = startChar > 0
                    ? BookResume.Tail(paragraph.TextSegments, startChar)
                    : paragraph.TextSegments;

                string wrappedText;
                if (page.ReservedAreas.Count > 0) {
                    // Use per-line width calculation for pages with reserved areas
                    wrappedText = BakTextWrapper.WrapParagraphWithReservedAreas(
                        segments, page, paragraph,
                        (int)(page.YOffset + nextCursorY), fontIndex, continuation: isContinuation);
                } else {
                    wrappedText = BakTextWrapper.WrapParagraph(
                        segments, baseWidth, isContinuation ? baseWidth : firstLineWidth, fontIndex);
                }

                // Split wrapped text into lines
                var allLines = wrappedText.Split('\n');
                int totalLines = allLines.Length;

                int startLine = 0;
                int remainingLines = totalLines - startLine;

                // Check how many lines fit in the remaining page space
                // bookText_layoutNextRun (@0x4cbb9) refuses a line whose bottom reaches
                // rect.bottom - 1, so a line needs its height PLUS two EGA rows (TASK-767).
                float availableSpace = page.Height - nextCursorY - LineFitSlack;
                int fittingLines;

                if (availableSpace < paragraph.LineSpacing) {
                    // Not enough space for even one line
                    bool isFirstContentOnPage = (paragraphIndex == startParagraph && !isContinuation)
                                             || (paragraphIndex == startParagraph && isContinuation && cursorY == 0);
                    if (isFirstContentOnPage) {
                        fittingLines = 1; // Force at least one line
                    } else {
                        // Stop — continue on next page
                        RenderPageNumber();
                        return (paragraphIndex, startLine);
                    }
                } else {
                    fittingLines = Mathf.FloorToInt(availableSpace / paragraph.LineSpacing);
                }

                bool paragraphSplit = fittingLines < remainingLines;
                int linesToShow = paragraphSplit ? fittingLines : remainingLines;
                float paragraphHeight = linesToShow * paragraph.LineSpacing;

                bool isJustify = paragraph.Alignment == GameData.Resources.Book.TextAlignment.Justify;

                // Render each wrapped line as its own object. Per-line lets us:
                //  - justify EVERY line except the paragraph's final one (ragged left), as the DOS
                //    original does — TMP's TopJustified can't, because our pre-wrapped '\n' breaks make
                //    every line look like a paragraph's final line, so nothing gets justified;
                //  - position each line at an exact LineSpacing interval (no font-line-height slack).
                for (int li = 0; li < linesToShow; li++) {
                    int absoluteLine = startLine + li;
                    float lineY = nextCursorY + li * paragraph.LineSpacing;
                    float lineScreenY = page.YOffset + lineY;
                    float lineLeft = ComputeLineLeftOffset(page, leftOffset, lineScreenY, paragraph.LineSpacing);
                    float lineWidth = page.Width - lineLeft - rightMargin;

                    var paraGo = new GameObject("Paragraph");
                    paraGo.transform.SetParent(clipRt, false);

                    var tmp = paraGo.AddComponent<TextMeshProUGUI>();

                    var rt = paraGo.GetComponent<RectTransform>();
                    rt.anchorMin = Vector2.up;
                    rt.anchorMax = Vector2.up;
                    rt.pivot = Vector2.up;
                    rt.anchoredPosition = new Vector2(lineLeft * sx, -lineY * sy);
                    rt.sizeDelta = new Vector2(lineWidth * sx, paragraph.LineSpacing * sy);

                    // Font selection
                    if (GameFonts.Book != null) {
                        tmp.font = GameFonts.Book;
                    }

                    // Justify all lines except the paragraph's actual final line (left-ragged). When the
                    // paragraph splits across pages, its final line is on a later page, so every line
                    // shown here is justified.
                    bool isParagraphFinalLine = !paragraphSplit && (li == linesToShow - 1);
                    if (isJustify) {
                        // Left-set; a line that is not the paragraph's last is spread below, by
                        // JustifyLikeTheOriginal, once its text is in.
                        tmp.textWrappingMode = TextWrappingModes.NoWrap;
                        tmp.overflowMode = TextOverflowModes.Overflow;
                        tmp.alignment = TextAlignmentOptions.TopLeft;
                    } else {
                        tmp.textWrappingMode = TextWrappingModes.NoWrap;
                        tmp.overflowMode = TextOverflowModes.Overflow;
                        tmp.alignment = MapAlignment(paragraph.Alignment);
                    }
                    tmp.fontSize = BookFontEmHeight * sx;
                    tmp.characterSpacing = 0;
                    tmp.wordSpacing = 0;
                    tmp.lineSpacing = 0;
                    tmp.margin = Vector4.zero;

                    // Build rich text for this line with per-segment formatting
                    var richText = new System.Text.StringBuilder();

                    // First-line indent: only the actual first line, not continuations, and not when
                    // the line is displaced by a reserved area
                    bool isFirstLine = (absoluteLine == 0) && !isContinuation;
                    bool displacedByReservedArea = lineLeft > leftOffset + 0.5f;
                    if (isFirstLine && !displacedByReservedArea && paragraph.StartIndent > 0)
                        richText.Append($"<space={paragraph.StartIndent * sx}px>");

                    int charOffset = GetCharOffsetAtLine(wrappedText, absoluteLine, segments);
                    AppendRichText(richText, allLines[absoluteLine], segments, palette, charOffset);

                    tmp.richText = true;
                    tmp.text = richText.ToString();
                    if (isJustify && !isParagraphFinalLine) {
                        JustifyLikeTheOriginal(tmp, allLines[absoluteLine], lineWidth * sx, MaxSpaceExtra * sx);
                    }

                    _pageObjects.Add(paraGo);
                }

                cursorY = nextCursorY + paragraphHeight;

                if (paragraphSplit) {
                    // Paragraph was split — next page continues from this paragraph at the split point
                    RenderPageNumber();
                    // The tail's offset is relative to where this page started; Tail drops leading
                    // spaces, so map through the full text rather than adding blindly.
                    return (paragraphIndex, BookResume.Absolute(paragraph.TextSegments, startChar,
                        GetCharOffsetAtLine(wrappedText, linesToShow, segments)));
                }

                paragraphIndex++;
                currentLineOffset = 0; // Reset line offset for subsequent paragraphs
            }

            RenderPageNumber();

            return (paragraphIndex, 0);
        }

        /// <summary>
        /// Enhanced: grabs the page on screen, lets <paramref name="showNext"/> draw the next one beneath
        /// it, then turns the grabbed page over (<see cref="BookPageCurl"/>). Cuts when nothing is drawn
        /// around the page to turn it over.
        /// </summary>
        public async Cysharp.Threading.Tasks.UniTask TurnPageAsync(System.Action showNext, System.Func<bool> skip) {
            BookPageCurl curl = BookPageCurl.Instance;
            bool captured = await curl.CaptureAsync();
            showNext();
            if (captured) {
                await curl.PlayAsync(skip);
            }
        }

        public void Show() => bookCanvas.enabled = true;
        public void Hide() {
            ClearPage();
            bookCanvas.enabled = false;
        }

        public Cysharp.Threading.Tasks.UniTask ShowAsync() {
            Show();
            return Cysharp.Threading.Tasks.UniTask.CompletedTask;
        }

        public Cysharp.Threading.Tasks.UniTask HideAsync() {
            Hide();
            return Cysharp.Threading.Tasks.UniTask.CompletedTask;
        }

        /// <summary>
        /// Computes the effective left offset for a text line at the given screen Y position.
        /// Lines overlapping a reserved area are pushed right; lines below it use the base offset.
        /// </summary>
        private static float ComputeLineLeftOffset(
            Page page, float baseLeftOffset, float lineScreenY, float lineHeight
        ) {
            float leftOffset = baseLeftOffset;
            foreach (var ra in page.ReservedAreas) {
                if (lineScreenY < ra.Y2 && lineScreenY + lineHeight > ra.Y) {
                    float newLeft = (ra.X2 + 1) - page.XOffset;
                    if (newLeft > leftOffset)
                        leftOffset = newLeft;
                }
            }
            return leftOffset;
        }

        private void ClearPage() {
            foreach (var go in _pageObjects)
                Destroy(go);
            _pageObjects.Clear();
        }

        /// <summary>
        /// Returns the character offset in the original (unwrapped) text corresponding to the
        /// start of line number <paramref name="lineNumber"/> in the wrapped text.
        /// Accounts for \n insertions and stripped leading spaces.
        /// </summary>
        private static int GetCharOffsetAtLine(
            string wrappedText, int lineNumber, IReadOnlyList<TextSegment> segments
        ) {
            int totalChars = 0;
            foreach (var seg in segments)
                totalChars += seg.Text.Length;

            int currentLine = 0;
            int origIdx = 0;

            for (int i = 0; i < wrappedText.Length && currentLine < lineNumber; i++) {
                char ch = wrappedText[i];
                if (ch == '\n') {
                    currentLine++;
                    // Skip stripped leading spaces in original text (same logic as AppendRichText)
                    while (origIdx < totalChars && GetOrigChar(segments, origIdx) == ' ')
                        origIdx++;
                } else {
                    origIdx++;
                }
            }
            return origIdx;
        }

        /// <summary>
        /// Builds rich text from pre-wrapped text, applying per-segment formatting.
        /// Maps characters in the wrapped text (which has \n inserted and leading spaces removed)
        /// back to their source segments for correct color/style tags.
        /// </summary>
        private static void AppendRichText(
            System.Text.StringBuilder richText,
            string wrappedText,
            IReadOnlyList<TextSegment> segments,
            Color[] palette,
            int origCharOffset = 0
        ) {
            // Build a map: original char index → segment index
            int totalChars = 0;
            foreach (var seg in segments)
                totalChars += seg.Text.Length;

            var segMap = new int[totalChars];
            int ci = 0;
            for (int s = 0; s < segments.Count; s++) {
                for (int c = 0; c < segments[s].Text.Length; c++)
                    segMap[ci++] = s;
            }

            // Walk the wrapped text, tracking position in the original text.
            // The wrapper inserts \n and strips leading spaces on continuation lines,
            // so we advance the original index only for non-\n characters.
            // origCharOffset allows starting from a later position (for paragraph continuations).
            int origIdx = origCharOffset;
            int prevSeg = -1;

            foreach (char ch in wrappedText) {
                if (ch == '\n') {
                    if (prevSeg >= 0) {
                        CloseSegmentTags(richText, segments[prevSeg]);
                        prevSeg = -1;
                    }
                    richText.Append('\n');

                    // The wrapper stripped leading spaces — advance origIdx past them
                    while (origIdx < totalChars && GetOrigChar(segments, origIdx) == ' ')
                        origIdx++;
                    continue;
                }

                int seg = origIdx < segMap.Length ? segMap[origIdx] : 0;
                if (seg != prevSeg) {
                    if (prevSeg >= 0) CloseSegmentTags(richText, segments[prevSeg]);
                    OpenSegmentTags(richText, segments[seg], palette);
                    prevSeg = seg;
                }

                richText.Append(ch);
                origIdx++;
            }

            if (prevSeg >= 0) CloseSegmentTags(richText, segments[prevSeg]);
        }

        private static char GetOrigChar(IReadOnlyList<TextSegment> segments, int index) {
            foreach (var seg in segments) {
                if (index < seg.Text.Length)
                    return seg.Text[index];
                index -= seg.Text.Length;
            }
            return '\0';
        }

        private static void OpenSegmentTags(
            System.Text.StringBuilder sb, TextSegment segment, Color[] palette
        ) {
            Color color = segment.Color < palette.Length
                ? palette[segment.Color]
                : Color.white;
            string hex = ColorUtility.ToHtmlStringRGB(color);
            sb.Append($"<color=#{hex}>");

            if ((segment.FontStyle & GameData.Resources.Book.FontStyle.Bold) != 0)
                sb.Append("<b>");
            if ((segment.FontStyle & GameData.Resources.Book.FontStyle.Italic) != 0)
                sb.Append("<i>");
            if ((segment.FontStyle & GameData.Resources.Book.FontStyle.Underlined) != 0)
                sb.Append("<u>");
        }

        private static void CloseSegmentTags(System.Text.StringBuilder sb, TextSegment segment) {
            if ((segment.FontStyle & GameData.Resources.Book.FontStyle.Underlined) != 0)
                sb.Append("</u>");
            if ((segment.FontStyle & GameData.Resources.Book.FontStyle.Italic) != 0)
                sb.Append("</i>");
            if ((segment.FontStyle & GameData.Resources.Book.FontStyle.Bold) != 0)
                sb.Append("</b>");
            sb.Append("</color>");
        }

        private static TextAlignmentOptions MapAlignment(GameData.Resources.Book.TextAlignment alignment) {
            return alignment switch {
                GameData.Resources.Book.TextAlignment.Left => TextAlignmentOptions.TopLeft,
                GameData.Resources.Book.TextAlignment.Right => TextAlignmentOptions.TopRight,
                GameData.Resources.Book.TextAlignment.Center => TextAlignmentOptions.Top,
                GameData.Resources.Book.TextAlignment.Justify => TextAlignmentOptions.TopJustified,
                _ => TextAlignmentOptions.TopLeft
            };
        }
    }
}
