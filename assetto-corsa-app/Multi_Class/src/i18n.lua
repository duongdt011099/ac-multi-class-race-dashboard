-- Translations. The language is the dashboard's: it writes it into the session file
-- (mcr_session.json, "language") when it starts a session. Texts live in src/lang/<code>.lua as flat
-- tables of key -> text; a key missing from a language falls back to English, then to the key itself.
--   local T = require("src/i18n")
--   T.t("lb.lap")                 -> "LAP"
--   T.t("cfg.classCars", "GT3", 4) -> string.format of the translated text
--   T.Banner("last_lap_1")        -> "banners/<code>/last_lap_1.png"
local I18n = {}

-- Every language the dashboard offers. Anything else (an older dashboard, a broken file) is English.
local SUPPORTED = {
  en = "en", es = "es", fr = "fr", de = "de", ["pt-BR"] = "pt_BR",
  ["zh-Hans"] = "zh_Hans", ja = "ja", ko = "ko", vi = "vi", ar = "ar",
}

-- Scripts the game's own UI font cannot draw: text in these languages goes through DirectWrite,
-- which takes the missing characters from the Windows fonts.
local NEEDS_DWRITE = { ["zh-Hans"] = true, ja = true, ko = true, vi = true, ar = true }

local english = nil
local current = nil
local code = "en"

local function load(name)
  local ok, tbl = pcall(require, "src/lang/" .. name)
  if ok and type(tbl) == "table" then return tbl end
  return {}
end

local function sessionFilePath()
  local ok, docs = pcall(function() return ac.getFolder(ac.FolderID.Documents) end)
  if not ok or type(docs) ~= "string" or docs == "" then return nil end
  return (docs:gsub("\\", "/")) .. "/Assetto Corsa/cfg/mcr_session.json"
end

-- The language named in the session file, or nil.
local function languageFromSessionFile()
  local path = sessionFilePath()
  if not path then return nil end
  local ok, text = pcall(function() return io.load and io.load(path) end)
  if not ok or type(text) ~= "string" then return nil end
  return text:match('"language"%s*:%s*"([^"]+)"')
end

-- Reads the language again; called when the app reads a new session file.
function I18n.Reload()
  local wanted = languageFromSessionFile()
  code = (wanted and SUPPORTED[wanted]) and wanted or "en"
  english = english or load("en")
  current = (code == "en") and english or load(SUPPORTED[code])
end

function I18n.Language() return code end

-- True when this language must be drawn with DirectWrite (see NEEDS_DWRITE).
function I18n.NeedsDWrite() return NEEDS_DWRITE[code] == true end

function I18n.IsRightToLeft() return code == "ar" end

function I18n.t(key, ...)
  if not current then I18n.Reload() end
  local text = current[key] or english[key] or key
  if select("#", ...) > 0 then
    local ok, formatted = pcall(string.format, text, ...)
    if ok then return formatted end
    local okEn, formattedEn = pcall(string.format, english[key] or key, ...)
    return okEn and formattedEn or text
  end
  return text
end

-- Like t, for a text about a count n (the first format argument): "<key>_one" is used when n is 1 and
-- the language has such a form.
function I18n.tn(key, n, ...)
  if not current then I18n.Reload() end
  if n == 1 and (current[key .. "_one"] or (current == english and english[key .. "_one"])) then
    return I18n.t(key .. "_one", n, ...)
  end
  return I18n.t(key, n, ...)
end

-- Messages that are both shown and logged: the game's log stays in English for debugging, the
-- player sees their own language. T.Msg keeps the key and its arguments (which may be messages too);
-- T.Text / T.English turn one into text. A plain string (a Lua error) passes through unchanged.
function I18n.Msg(key, ...)
  return { msgKey = key, n = select("#", ...), ... }
end

local function resolve(m, table_)
  if type(m) ~= "table" or m.msgKey == nil then return m end
  local args = {}
  for i = 1, m.n do args[i] = resolve(m[i], table_) end
  local text = table_[m.msgKey] or english[m.msgKey] or m.msgKey
  if m.n == 0 then return text end
  local ok, formatted = pcall(string.format, text, unpack(args, 1, m.n))
  if ok then return formatted end
  local okEn, formattedEn = pcall(string.format, english[m.msgKey] or m.msgKey, unpack(args, 1, m.n))
  return okEn and formattedEn or text
end

function I18n.Text(m)
  if not current then I18n.Reload() end
  return tostring(resolve(m, current))
end

function I18n.English(m)
  if not current then I18n.Reload() end
  return tostring(resolve(m, english))
end

-- Upper case for UTF-8 text. string.upper only knows A-Z, so it leaves accented letters lower case
-- ("Âm nhạc" -> "ÂM NHạC", "Général" -> "GéNéRAL"). This also maps Latin-1, Latin Extended-A, the
-- Vietnamese letters (ơ ư and the U+1EA0 block); scripts without case (CJK, Arabic) pass through.
local function upperCode(c)
  if c >= 0x61 and c <= 0x7A then return c - 0x20 end
  if c < 0xE0 then return c end
  if c <= 0xFE then return (c == 0xF7) and c or c - 0x20 end
  if c == 0xFF then return 0x178 end
  if c <= 0x137 then return (c >= 0x100 and c % 2 == 1) and c - 1 or c end
  if c >= 0x139 and c <= 0x148 then return (c % 2 == 0) and c - 1 or c end
  if c >= 0x14A and c <= 0x177 then return (c % 2 == 1) and c - 1 or c end
  if c >= 0x179 and c <= 0x17E then return (c % 2 == 0) and c - 1 or c end
  if c == 0x1A1 then return 0x1A0 end   -- ơ
  if c == 0x1B0 then return 0x1AF end   -- ư
  if c >= 0x1EA0 and c <= 0x1EF9 then return (c % 2 == 1) and c - 1 or c end
  return c
end

local function encode(c)
  if c < 0x80 then return string.char(c) end
  if c < 0x800 then return string.char(0xC0 + math.floor(c / 0x40), 0x80 + c % 0x40) end
  return string.char(0xE0 + math.floor(c / 0x1000), 0x80 + math.floor(c / 0x40) % 0x40, 0x80 + c % 0x40)
end

function I18n.Upper(text)
  text = tostring(text or "")
  if not text:find("[\128-\255]") then return string.upper(text) end
  local out = {}
  for ch in text:gmatch("[%z\1-\127\194-\244][\128-\191]*") do
    local b1, b2, b3 = ch:byte(1, 3)
    local c
    if #ch == 1 then c = b1
    elseif #ch == 2 then c = (b1 - 0xC0) * 0x40 + (b2 - 0x80)
    elseif #ch == 3 then c = (b1 - 0xE0) * 0x1000 + (b2 - 0x80) * 0x40 + (b3 - 0x80)
    end
    local u = c and upperCode(c)
    out[#out + 1] = (u and u ~= c) and encode(u) or ch
  end
  return table.concat(out)
end

-- Path of a banner picture in the current language (made by banner-source/make-banners.ps1).
function I18n.Banner(name)
  if not current then I18n.Reload() end
  return "banners/" .. code .. "/" .. name .. ".png"
end

return I18n
