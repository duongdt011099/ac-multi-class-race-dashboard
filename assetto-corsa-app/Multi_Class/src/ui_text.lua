-- Text for ImGui windows (the configuration window, tooltips) in any language. The game's UI font only
-- covers Latin and a few other scripts, so for Chinese, Japanese, Korean, Vietnamese and Arabic the text
-- is drawn with DirectWrite instead, which takes the characters from the Windows fonts and shapes
-- Arabic. Latin languages keep the plain ImGui text the window was designed with.
local T = require("src/i18n")

local UT = {}

local FONT = "Segoe UI"
local FONT_BOLD = "Segoe UI;Weight=SemiBold"
-- DirectWrite sizes that match the ImGui fonts they stand in for.
local SIZES = { main = 14, small = 12, title = 22 }

local hasDWrite = type(ui.pushDWriteFont) == "function" and type(ui.dwriteText) == "function"
    and type(ui.measureDWriteText) == "function"

local sizeStack = {}

local function dwrite() return hasDWrite and T.NeedsDWrite() end

local function currentSize() return SIZES[sizeStack[#sizeStack] or "main"] end

-- Stands in for ui.pushFont(ui.Font.Small / Title): name is "small", "title" or "main".
function UT.PushFont(name)
  sizeStack[#sizeStack + 1] = name
  if not dwrite() then
    ui.pushFont(name == "title" and ui.Font.Title or name == "small" and ui.Font.Small or ui.Font.Main)
  end
end

function UT.PopFont()
  sizeStack[#sizeStack] = nil
  if not dwrite() then ui.popFont() end
end

local function fontName() return (sizeStack[#sizeStack] == "title") and FONT_BOLD or FONT end

function UT.Measure(text)
  if not dwrite() then return ui.measureText(text) end
  ui.pushDWriteFont(fontName())
  local size = ui.measureDWriteText(text, currentSize())
  ui.popDWriteFont()
  return size
end

function UT.Text(text, color)
  if not dwrite() then
    if color then ui.textColored(text, color) else ui.text(text) end
    return
  end
  ui.pushDWriteFont(fontName())
  ui.dwriteText(text, currentSize(), color or rgbm(1, 1, 1, 1))
  ui.popDWriteFont()
end

-- The characters of a UTF-8 string, so a long word is never cut in the middle of a character.
local function chars(text)
  local out = {}
  for ch in text:gmatch("[%z\1-\127\194-\244][\128-\191]*") do out[#out + 1] = ch end
  return out
end

-- Splits text into lines no wider than maxW, breaking at spaces and, for a word too long on its own
-- (a path, or Chinese and Japanese text, which has no spaces), between characters.
function UT.WrapLines(text, maxW)
  local lines, line = {}, ""
  local function flush() if line ~= "" then lines[#lines + 1] = line; line = "" end end
  for word in tostring(text):gmatch("%S+") do
    local candidate = (line == "") and word or (line .. " " .. word)
    if UT.Measure(candidate).x <= maxW then
      line = candidate
    else
      flush()
      if UT.Measure(word).x > maxW then
        local piece = ""
        for _, ch in ipairs(chars(word)) do
          if piece ~= "" and UT.Measure(piece .. ch).x > maxW then
            lines[#lines + 1] = piece
            piece = ch
          else
            piece = piece .. ch
          end
        end
        word = piece
      end
      line = word
    end
  end
  flush()
  if #lines == 0 then lines[1] = "" end
  return lines
end

local TOOLTIP_WIDTH = 420

-- image, imageSize: optional picture shown above the text, which then wraps to the picture's width.
function UT.Tooltip(text, image, imageSize)
  if type(ui.beginTooltip) ~= "function" or not (image or dwrite()) then
    ui.setTooltip(text)
    return
  end
  ui.beginTooltip()
  if image then ui.image(image, imageSize) end
  local lines = UT.WrapLines(text, image and imageSize.x or TOOLTIP_WIDTH)
  if T.IsRightToLeft() then
    -- Right-to-left: every line ends at the same right edge.
    local widest = image and imageSize.x or 0
    for _, l in ipairs(lines) do widest = math.max(widest, UT.Measure(l).x) end
    local x0 = ui.getCursor().x
    for _, l in ipairs(lines) do
      ui.setCursor(vec2(x0 + widest - UT.Measure(l).x, ui.getCursor().y))
      UT.Text(l)
    end
  else
    for _, l in ipairs(lines) do UT.Text(l) end
  end
  ui.endTooltip()
end

-- A button whose label may be in any script. Returns true when clicked.
function UT.Button(label, id)
  if not dwrite() then return ui.button(label .. "##" .. (id or label)) end
  local size = UT.Measure(label)
  local pad = vec2(10, 6)
  local pos = ui.getCursor()
  local clicked = ui.button("##" .. (id or label), size + pad * 2)
  local textPos = pos + pad
  ui.pushDWriteFont(fontName())
  ui.dwriteDrawText(label, currentSize(), textPos, rgbm(1, 1, 1, 1))
  ui.popDWriteFont()
  return clicked
end

-- A radio button with its label drawn beside it. Returns true when clicked.
function UT.Radio(label, active, id)
  if not dwrite() then return ui.radioButton(label .. "##" .. (id or label), active) end
  local clicked = ui.radioButton("##" .. (id or label), active)
  ui.sameLine()
  UT.Text(label)
  if type(ui.itemClicked) == "function" and ui.itemClicked() then clicked = true end
  return clicked
end

return UT
