# 展示素材

- poster.png：品牌宣传海报，使用内置 image_gen 工具生成；不是软件截图。参考本项目自有 Writer.png 标志。
- editor.png：实际编辑器恢复后的测试文档，来自本机实机恢复验收。
- assistant.png：实际聊天历史恢复及助手宽度调整的验收截图；内容为合成的测试故事，不含用户私有文档。
- workspace.png：实际工作区与“保留工作区并退出”入口。
- paper.png：实际纸张菜单、尺寸与纵横方向选中状态。

以上截图在选入前已人工查看，来自项目测试样本；不含 API Key、登录令牌、本机环境清单或第三方产品素材。只有这些明确选取的展示图片入库，原 evidence/ 目录继续排除。

README 的居中品牌区、导航和图文功能结构参考 [PowerToys 的 README](https://github.com/microsoft/PowerToys/blob/main/README.md) 与 [MarkText 的 README](https://github.com/marktext/marktext/blob/develop/README.md)；项目文案、海报与实机截图独立制作，没有复制其图片或宣称对应功能。

## 海报生成记录

模式：内置 image_gen；用途：ads-marketing / GitHub README 品牌海报。

最终提示词：

```text
Use case: ads-marketing. Create a premium landscape product-brand poster for the Windows writing app 独立文字 / IndependentOffice, for the top of its GitHub README. Reference image is the app's existing logo: preserve its navy rounded-square, white paper and mint pen identity accurately; this is brand reference, not a request to redesign the logo. Composition: wide 2:1 editorial product launch poster, exquisite restrained Swiss typography and generous negative space. Left half a small accurate app logo, large beautifully typeset Chinese title '独立文字', refined smaller English line 'IndependentOffice', below it the exact Chinese tagline '让想法，自然成文。'. Small quiet footer text 'Windows 文档编辑器 · 开发预览版'. Right half: sculptural floating ivory paper sheets and one subtly translucent folded glass sheet, elegantly layered at an angle, with a mint diagonal pen motif taken from the logo. No fabricated app UI, no screenshot, no laptop, no invented functionality. Background: midnight navy-to-charcoal softly graduated matte field, delicate mint light diffusing behind the paper, faint subtle glass grain and dimensional edge lighting, warm ivory surfaces, mint and very subtle blue accents. Extremely polished high-end desktop productivity brand feeling, calm, spacious, elegant and confident. Large title is the focal point, typography must be accurate and crisp. Keep a safe margin on all edges. No stars, awards, user counts, license badges, sponsorship claims, watermarks or other company logos. Make an original product poster, not an imitation of an existing company's poster.
```
