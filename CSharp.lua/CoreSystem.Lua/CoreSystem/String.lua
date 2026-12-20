--[[
Copyright 2017 YANG Huan (sy.yanghuan@gmail.com).

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

  http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
--]]

local System = System
local Char = System.Char
local throw = System.throw
local emptyFn = System.emptyFn
local lengthFn = System.lengthFn
local systemToString = System.toString
local debugsetmetatable = System.debugsetmetatable
local ArgumentException = System.ArgumentException
local ArgumentNullException = System.ArgumentNullException
local ArgumentOutOfRangeException = System.ArgumentOutOfRangeException
local FormatException = System.FormatException
local IndexOutOfRangeException = System.IndexOutOfRangeException

local string = string
local char = string.char
local rep = string.rep
local lower = string.lower
local upper = string.upper
local byte = string.byte
local sub = string.sub
local find = string.find
local gsub = string.gsub

local table = table
local tconcat = table.concat
local unpack = table.unpack
local getmetatable = getmetatable
local setmetatable = setmetatable
local select = select
local type = type
local tonumber = tonumber
local String

-- A value as text, by the type of the sequence it is in: a char is its character, an enum its name.
local function toString(t, T, format)
  if T == Char then return Char.ToString(t) end  -- charText, below: a char from 256 up is its UTF-8
  if T and T.class == "E" then return System.EnumToString(t, T, format) end
  return systemToString(t, format)
end

local function checkIndex(value, startIndex, count)
  if value == nil then throw(ArgumentNullException("value")) end
  local len = #value
  if not startIndex then
    startIndex, count = 0, len
  elseif not count then
    if startIndex < 0 or startIndex > len then
      throw(ArgumentOutOfRangeException("startIndex"))
    end
    count = len - startIndex
  else
    if startIndex < 0 or startIndex > len then
      throw(ArgumentOutOfRangeException("startIndex"))
    end
    if count < 0 or count > len - startIndex then
      throw(ArgumentOutOfRangeException("count"))
    end
  end
  return startIndex, count, len
end

-- https://stackoverflow.com/questions/7983574/how-to-write-a-unicode-symbol-in-lua
local bytemarkers = { {0x7FF,192}, {0xFFFF,224}, {0x1FFFFF,240} }
local function utf8(decimal)
  if decimal < 128 then return char(decimal) end
  local charbytes = {}
  for i = 1, #bytemarkers do
    local vals = bytemarkers[i]
    if decimal<=vals[1] then
      for b = i + 1, 2, -1 do
        local mod = decimal%64
        decimal = (decimal-mod)/64
        charbytes[b] = char(128+mod)
      end
      charbytes[1] = char(vals[2]+decimal)
      break
    end
  end
  return tconcat(charbytes)
end

-- A char as text. A string is bytes, and a char below 256 is one of them, as text[i] reads it; a char from 256 up
-- cannot be a byte, and is its UTF-8 bytes. Char.ToString, and so StringBuilder, writes a char by this rule too.
local function charText(c)
  if c < 256 then return char(c) end
  return utf8(c)
end
Char.ToString = charText

-- The case of a text. A text with no byte from 0x80 up is Lua's own upper and lower. In any other the letters are read as
-- UTF-8 and mapped as .NET's invariant culture does, through the tables Char.ToUpper and Char.ToLower read (the Basic
-- Multilingual Plane: Latin, Greek, Cyrillic, Armenian, Georgian and the rest); a letter outside it, a letter with no case,
-- and every byte that is no whole well-formed letter stay as they are. Nothing here reads the C library's locale or the
-- utf8 library: the ASCII letters of such a text are mapped by their numbers too, so every machine gives the same text.
-- A letter's case can be longer or shorter in bytes (U+017F is two, its capital S one), so the text's length can change;
-- a search that gives an index (IndexOf, LastIndexOf, Replace) folds by a table that leaves such a letter alone, so its
-- index is the text's own.
-- shortcut: a letter whose case maps to a different number of bytes is not found by an ignoring-case IndexOf, LastIndexOf
-- or Replace of another case (it is by Equals, Compare, Contains, StartsWith, EndsWith and a comparer); U+0130 and U+0131
-- have no invariant case, as in .NET's invariant culture; a culture Compare ignoring case calls U+1E9B and its capital equal, where ICU does not.
-- The code of the letter a run of bytes starts with (a lead byte and the continuation bytes after it), and its length in
-- bytes; nil when the run holds no whole well-formed letter: too few bytes, an overlong form, a surrogate, past U+10FFFF.
local function letterOf(run)
  local b1, b2, b3, b4 = byte(run, 1, 4)
  if b1 < 0xE0 then
    if b2 then
      return (b1 - 0xC0) * 64 + (b2 - 0x80), 2
    end
  elseif b1 < 0xF0 then
    if b3 then
      local code = (b1 - 0xE0) * 4096 + (b2 - 0x80) * 64 + (b3 - 0x80)
      if code >= 0x800 and (code < 0xD800 or code > 0xDFFF) then
        return code, 3
      end
    end
  elseif b4 then
    local code = ((b1 - 0xF0) * 64 + (b2 - 0x80)) * 4096 + (b3 - 0x80) * 64 + (b4 - 0x80)
    if code >= 0x10000 and code <= 0x10FFFF then
      return code, 4
    end
  end
end

-- What each run (an ASCII letter or a lead byte, then any continuation bytes) is turned into: a text, or false for
-- itself. A run of up to 4 bytes is kept once it is worked out; a longer one is stray bytes after a letter.
local function caseTable(first, last, change, map, sameLength, keepAscii)
  local cache = {}
  return setmetatable(cache, { __index = function (t, run)
    local result = false
    local b = byte(run)
    if b < 0x80 then
      if b >= first and b <= last then
        result = char(b + change) .. sub(run, 2)
      end
    else
      local code, length = letterOf(run)
      if code then
        local mapped = map(code)
        if mapped ~= code and not (keepAscii and mapped < 0x80) then
          local text = utf8(mapped)
          if not sameLength or #text == length then
            result = text .. sub(run, length + 1)
          end
        end
      end
    end
    if #run <= 4 then
      cache[run] = result
    end
    return result
  end })
end

-- Whether a text has no byte from 0x80 up. The utf8 library, when the game has it, counts a text's letters in one pass of C
-- (as many as its bytes only when none is from 0x80 up, and nil for text that is not UTF-8); without it a pattern looks.
-- Either way the answer is the same, and the library is not counted on.
local utf8Length = type(_G) == "table" and type(rawget(_G, "utf8")) == "table" and rawget(_G, "utf8").len or nil
local isAscii
if utf8Length then
  isAscii = function (s) return utf8Length(s) == #s end
else
  isAscii = function (s) return not find(s, "[\128-\255]") end
end

local upperPattern = "[a-z\194-\244][\128-\191]*"
local lowerPattern = "[A-Z\194-\244][\128-\191]*"
local function mapUpper(code) return Char.ToUpper(code) end
local upperAll = caseTable(97, 122, -32, mapUpper, false)
local lowerAll = caseTable(65, 90, 32, function (code) return Char.ToLower(code) end, false)
local upperFold = caseTable(97, 122, -32, mapUpper, false, true)
local upperFoldSameLength = caseTable(97, 122, -32, mapUpper, true, true)

local function toUpper(s)
  if isAscii(s) then
    return upper(s)
  end
  return (gsub(s, upperPattern, upperAll))
end

local function toLower(s)
  if isAscii(s) then
    return lower(s)
  end
  return (gsub(s, lowerPattern, lowerAll))
end

-- What a comparison that ignores case upper-cases by, as .NET's OrdinalIgnoreCase does: no letter from 0x80 up becomes an
-- ASCII letter (U+017F is not an S there, though its ToUpper is).
local function foldUpper(s)
  if isAscii(s) then
    return upper(s)
  end
  return (gsub(s, upperPattern, upperFold))
end

-- The same, for a search that gives an index.
local function foldUpperSameLength(s)
  if isAscii(s) then
    return upper(s)
  end
  return (gsub(s, upperPattern, upperFoldSameLength))
end
System.upperText = foldUpper

-- The white space of Trim() and Split(), as char.IsWhiteSpace has it below 256: space, tab, line feed, vertical tab,
-- form feed, carriage return, and U+0085 and U+00A0 as a string literal writes them (UTF-8, two bytes). A lone byte 85
-- or A0 (a char made at run time) is left out: it may be the end of another character's UTF-8 (C3 A0 is "à"). The
-- Unicode spaces from 256 up are left out too.
local whiteSpace = { " ", "\t", "\n", "\v", "\f", "\r", "\u{85}", "\u{A0}" }

-- The same by bytes, which textAt and textBefore read for white space rather than going through its texts.
local asciiWhiteSpace = { [9] = true, [10] = true, [11] = true, [12] = true, [13] = true, [32] = true }

-- The length of the white space that starts at i of s and ends by j, or 0.
local function whiteSpaceAt(s, i, j)
  local b = byte(s, i)
  if asciiWhiteSpace[b] then return 1 end
  if b == 0xC2 and i < j then
    b = byte(s, i + 1)
    if b == 0x85 or b == 0xA0 then return 2 end
  end
  return 0
end

-- The length of the white space that ends at j of s and starts from i, or 0.
local function whiteSpaceBefore(s, i, j)
  local b = byte(s, j)
  if asciiWhiteSpace[b] then return 1 end
  if (b == 0x85 or b == 0xA0) and i < j and byte(s, j - 1) == 0xC2 then return 2 end
  return 0
end

-- The texts of a set of chars: a char[] or a span of chars (a table), or a span over a string (a string, whose bytes
-- are the chars).
local function charsOf(chars)
  local texts = {}
  if type(chars) == "string" then
    for i = 1, #chars do
      texts[i] = sub(chars, i, i)
    end
  else
    for i = 0, chars:getLength() - 1 do
      texts[i + 1] = charText(chars:get(i))
    end
  end
  return texts
end

-- The texts of the chars Trim or Split was given: a char or chars written out, a set (see charsOf), or none; an
-- empty set or none is white space.
local function charTexts(chars, ...)
  local texts
  if chars == nil then
    return whiteSpace
  elseif type(chars) == "number" then
    texts = { charText(chars) }
    for i = 1, select("#", ...) do
      texts[i + 1] = charText((select(i, ...)))
    end
  else
    texts = charsOf(chars)
  end
  if #texts == 0 then
    return whiteSpace
  end
  return texts
end

-- The length of the first of texts that starts at i of s and ends by j, or 0.
local function textAt(s, i, j, texts)
  if texts == whiteSpace then
    return whiteSpaceAt(s, i, j)
  end
  for k = 1, #texts do
    local t = texts[k]
    local n = #t
    if n == 1 then
      if byte(s, i) == byte(t) then return 1 end
    elseif n - 1 <= j - i and byte(s, i) == byte(t) and sub(s, i, i + n - 1) == t then
      return n
    end
  end
  return 0
end

-- The length of the first of texts that ends at j of s and starts from i, or 0.
local function textBefore(s, i, j, texts)
  if texts == whiteSpace then
    return whiteSpaceBefore(s, i, j)
  end
  for k = 1, #texts do
    local t = texts[k]
    local n = #t
    if n == 1 then
      if byte(s, j) == byte(t) then return 1 end
    elseif n - 1 <= j - i and byte(s, j) == byte(t, n) and sub(s, j - n + 1, j) == t then
      return n
    end
  end
  return 0
end

-- The first place from i to j of s that starts none of texts, or j + 1.
local function skipStart(s, i, j, texts)
  while i <= j do
    local n = textAt(s, i, j, texts)
    if n == 0 then break end
    i = i + n
  end
  return i
end

-- The last place from j back to i of s that ends none of texts, or i - 1.
local function skipEnd(s, i, j, texts)
  while j >= i do
    local n = textBefore(s, i, j, texts)
    if n == 0 then break end
    j = j - n
  end
  return j
end

local function ctor(String, value, startIndex, count)
  if type(value) == "number" then
    if startIndex <= 0 then throw(ArgumentOutOfRangeException("count")) end
    return rep(charText(value), startIndex)
  end
  startIndex, count = checkIndex(value, startIndex, count)
  local found
  for i = startIndex + 1, startIndex + count do
    local c = value[i]
    if c >= 256 then
      found = true
      break
    end
  end
  if not found then
    return char(unpack(value, startIndex + 1, startIndex + count))
  end
  local t, index = {}, 1
  for i = startIndex + 1, startIndex + count do
    local c = value[i]
    t[index] = charText(c)
    index = index + 1
  end
  return tconcat(t)
end

local function get(this, index)
  local c = byte(this, index + 1)
  if not c then
    throw(IndexOutOfRangeException())
  end
  return c
end

-- Ordinal: by bytes, giving the difference of the first that differ or else of the lengths, as .NET gives that of the
-- chars (CompareOrdinal("a", "B") is 31); ignoring case, of the letters upper-cased. Otherwise by the culture's rule, as
-- .NET's string.Compare, CompareTo, Sort and OrderBy do: letters before their case, then a lower-case letter before its
-- upper case ("a", "A", "b", "B").
-- shortcut: the culture's rule is .NET's for ASCII letters and digits only. ICU also puts every symbol before the digits
-- (here ":" and "~" come after them) and weighs a hyphen lightly, and orders letters from 0x80 up by their own rules
-- (here by their bytes); revisit if a map sorts such text.
local function compare(strA, strB, ignoreCase, ordinal)
  if strA == nil then
    if strB == nil then
      return 0
    end
    return -1
  elseif strB == nil then
    return 1
  end

  if ordinal then
    if ignoreCase then
      strA, strB = foldUpper(strA), foldUpper(strB)
    end
    if strA == strB then
      return 0
    end
    for i = 1, #strA do
      local a, b = byte(strA, i), byte(strB, i)
      if b == nil then
        return #strA - #strB
      end
      if a ~= b then
        return a - b
      end
    end
    return #strA - #strB
  end

  if ignoreCase and foldUpper(strA) == foldUpper(strB) then
    return 0
  end
  local a, b = toLower(strA), toLower(strB)
  if a ~= b then
    return a < b and -1 or 1
  end
  if ignoreCase or strA == strB then
    return 0
  end
  -- At the first letter that differs in case, the upper-case one has the smaller byte and comes after.
  return strA < strB and 1 or -1
end

-- CompareOptions.Ordinal and OrdinalIgnoreCase; any other with IgnoreCase (1) ignores case by the culture's rule.
local function compareOptions(options)
  local ordinal = options == 1073741824 or options == 268435456
  return options == 268435456 or (not ordinal and options % 2 ~= 0), ordinal
end

-- A StringComparison other than 0 to 5, which .NET refuses after a null argument and before an index out of range.
local function throwBadComparison()
  throw(ArgumentException("The string comparison type passed in is currently not supported.", "comparisonType"))
end

-- A comparison that is a number (a StringComparison, not ignoreCase) must be one of the six.
local function checkComparison(comparison)
  if type(comparison) == "number" and (comparison < 0 or comparison > 5) then
    throwBadComparison()
  end
end

-- A StringComparison: CurrentCulture to InvariantCultureIgnoreCase are 0 to 3, Ordinal 4, OrdinalIgnoreCase 5.
local function comparison(ignoreCase)
  checkComparison(ignoreCase)
  if type(ignoreCase) == "number" then
    return ignoreCase % 2 ~= 0, ignoreCase >= 4
  end
  return ignoreCase, false
end

local function compareFull(...)
  local n = select("#", ...)
  if n == 2 then
    return compare(...)
  elseif n == 3 then
    local strA, strB, ignoreCase = ...
    return compare(strA, strB, comparison(ignoreCase))
  elseif n == 4 then
    local strA, strB, ignoreCase, options = ...
    local ordinal = false
    if type(options) == "number" then
      ignoreCase, ordinal = compareOptions(options)
    end
    return compare(strA, strB, ignoreCase, ordinal)
  else
    local strA, indexA, strB, indexB, length, ignoreCase, options = ...
    local ordinal = false
    if type(ignoreCase) == "number" then
      ignoreCase, ordinal = comparison(ignoreCase)
    elseif type(options) == "number" then
      ignoreCase, ordinal = compareOptions(options)
    end
    checkIndex(strA, indexA, length)
    checkIndex(strB, indexB, length)
    strA, strB = sub(strA, indexA + 1, indexA +  length), sub(strB, indexB + 1, indexB + length)
    return compare(strA, strB, ignoreCase, ordinal)
  end
end

local function compareOrdinal(strA, indexA, strB, indexB, length)
  if strB == nil and indexB == nil then
    return compare(strA, indexA, false, true)
  end
  checkIndex(strA, indexA, length)
  checkIndex(strB, indexB, length)
  return compare(sub(strA, indexA + 1, indexA + length), sub(strB, indexB + 1, indexB + length), false, true)
end

local function concat(...)
  local t = {}
  local count = 1
  local len = select("#", ...)
  if len == 1 then
    local v = ...
    if System.isEnumerableLike(v) then
      local T = v.__genericT__
      for _, v in System.each(v) do
        t[count] = toString(v, T)
        count = count + 1
      end
    else
      return toString(v)
    end
  else
    for i = 1, len do
      local v = select(i, ...)
      t[count] = toString(v)
      count = count + 1
    end
  end
  return tconcat(t)
end

local function equals(this, value, comparisonType)
  if not comparisonType then
    return this == value
  end
  if comparisonType < 0 or comparisonType > 5 then throwBadComparison() end
  return compare(this, value, comparisonType % 2 ~= 0, comparisonType >= 4) == 0
end

local function throwFormatError()
  throw(FormatException("Input string was not in a correct format."))
end

local function formatBuild(format, len, select, ...)
  local t, count = {}, 1
  local i, j, s = 1
  while true do
    local startPos  = i
    while true do
      i, j, s = find(format, "([{}])", i)
      if not i then
        if count == 1 then
          return format
        end
        t[count] = sub(format, startPos)
        return table.concat(t)
      end
      local pos = i - 1
      i = i + 1
      local c = byte(format, i)
      if not c then throwFormatError() end
      if s == '{' then
        if c == 123 then
          i = i + 1
        else
          pos = i - 2
          if pos >= startPos then
            t[count] = sub(format, startPos, pos)
            count = count + 1
          end
          break
        end
      else
        if c == 125 then
          i = i + 1
        else
          throwFormatError()
        end
      end
      if pos >= startPos then
        t[count] = sub(format, startPos, pos)
        count = count + 1
      end
      t[count] = s
      count = count + 1
      startPos = i
    end
    local r, alignment, formatString
    i, j, s, r = find(format, "^(%d+)(.-)}", i)
    if not i then throwFormatError() end
    s = tonumber(s) + 1
    if s > len then throwFormatError() end
    if r ~= "" then
      local i, j, c, d = find(r, "^,([-]?)(%d+)")
      if i then
        alignment = tonumber(d)
        if c == '-' then alignment = -alignment end
        i = j + 1
      end
      i, j, c = find(r, "^:(.*)$", i)
      if i then
        formatString = c
      elseif not alignment then
        throwFormatError()
      end
    end
    s = select(s, ...)
    if s ~= nil and s ~= System.null then
      s = toString(s, false, formatString)
      if alignment then
        s = ("%" .. alignment .. "s"):format(s)
      end
      t[count] = s
      count = count + 1
    end
    i = j + 1
  end
end

local function selectTable(i, t)
  return t[i]
end

local function formatArgs(format, ...)
  if format == nil then throw(ArgumentNullException()) end
  local len = select("#", ...)
  if len == 1 then
    local args = ...
    if System.isArrayLike(args) then
      return formatBuild(format, #args, selectTable, args)
    end
  end
  return formatBuild(format, len, select, ...)
end

local function format(format, ...)
  if type(format) ~= "string" and type((...)) == "string" then
    -- shortcut: Format(provider, format, ...): the core has no cultures, and its CultureInfo.InvariantCulture is nil, so
    -- a first argument that is no string, before one that is, is taken for the provider and passed over. A null format
    -- given before a string argument (Format(null, "x")) is then formatted where .NET throws; revisit if the core gets
    -- cultures.
    return formatArgs(...)
  end
  return formatArgs(format, ...)
end

local function isNullOrEmpty(value)
  return value == nil or #value == 0
end

-- White space as Trim has it (whiteSpace): Lua's %s, and U+0085 and U+00A0 as a literal writes them.
local function isNullOrWhiteSpace(value)
  if value == nil then
    return true
  end
  -- The first byte that is no ASCII white space: most text ends the test there.
  local i = find(value, "[^%s]")
  if i == nil then
    return true
  end
  if byte(value, i) ~= 0xC2 then
    return false
  end
  return find((gsub(value, "\xC2[\x85\xA0]", "")), "^%s*$") ~= nil
end

local function joinEnumerable(separator, values)
  if values == nil then throw(ArgumentNullException("values")) end
  if type(separator) == "number" then
    separator = charText(separator)
  end
  local T = values.__genericT__
  local t = {}
  local len = 1
  -- A null item is "", with its separators, as in .NET ("a,,b").
  for _, v in System.each(values) do
    t[len] = v ~= nil and toString(v, T) or ""
    len = len + 1
  end
  return tconcat(t, separator)
end

local function joinParams(separator, ...)
  if type(separator) == "number" then
    separator = charText(separator)
  end
  local t = {}
  local len = 1
  local n = select("#", ...)
  if n == 1 then
    local values = ...
    if System.isArrayLike(values) then
      for i = 0, #values - 1 do
        local v = values:get(i)
        t[len] = v ~= nil and toString(v) or ""
        len = len + 1
      end
      return tconcat(t, separator)
    end
  end
  for i = 1, n do
    local v = select(i, ...)
    t[len] = v ~= nil and toString(v) or ""
    len = len + 1
  end
  return tconcat(t, separator)
end

local function join(separator, value, startIndex, count)
  if type(separator) == "number" then
    separator = charText(separator)
  end
  local t = {}
  local len = 1
  if startIndex then
    checkIndex(value, startIndex, count)
    for i = startIndex + 1, startIndex + count do
      local v = value[i]
      t[len] = (v ~= nil and v ~= System.null) and v or ""
      len = len + 1
    end
  else
    for _, v in System.each(value) do
      t[len] = v ~= nil and v or ""
      len = len + 1
    end
  end
  return tconcat(t, separator)
end

local function compareToObj(this, v)
  if v == nil then return 1 end
  if type(v) ~= "string" then
    throw(ArgumentException("Arg_MustBeString"))
  end
  return compare(this, v)
end

local function contains(this, value, comparisonType)
  if value == nil then throw(ArgumentNullException("value")) end
  if type(value) == "number" then
    value = charText(value)
  end
  if comparisonType then
    if comparisonType < 0 or comparisonType > 5 then throwBadComparison() end
    local ignoreCase = comparisonType % 2 ~= 0
    if ignoreCase then
      this, value = foldUpper(this), foldUpper(value)
    end
  end
  return find(this, value, 1, true) ~= nil
end

local function copyTo(this, sourceIndex, destination, destinationIndex, count)
  if destination == nil then throw(ArgumentNullException("destination")) end
  if count < 0 then throw(ArgumentOutOfRangeException("count")) end
  local len = #this
  if sourceIndex < 0 or count > len - sourceIndex then throw(ArgumentOutOfRangeException("sourceIndex")) end
  if destinationIndex > #destination - count or destinationIndex < 0 then throw(ArgumentOutOfRangeException("destinationIndex")) end
  if count > 0 then
    destinationIndex = destinationIndex + 1
    for i = sourceIndex + 1, sourceIndex + count do
      destination[destinationIndex] = byte(this, i)
      destinationIndex = destinationIndex + 1
    end
  end
end

-- A comparison is a StringComparison (odd ignores case) or a bool (ignoreCase).
local function ignoresCase(comparison)
  return comparison == true or (type(comparison) == "number" and comparison % 2 ~= 0)
end

-- A char is its number.
local function prefixArguments(this, value, comparison)
  if value == nil then throw(ArgumentNullException("value")) end
  if type(value) == "number" then
    value = charText(value)
  end
  checkComparison(comparison)
  if ignoresCase(comparison) then
    return foldUpper(this), foldUpper(value)
  end
  return this, value
end

local function endsWith(this, suffix, comparison)
  this, suffix = prefixArguments(this, suffix, comparison)
  return suffix == "" or sub(this, -#suffix) == suffix
end

local function equalsObj(this, v)
  if type(v) == "string" then
    return this == v
  end
  return false
end

local CharEnumerator = System.define("System.CharEnumerator", {
  base = { System.IEnumerator_1(System.Char), System.IDisposable, System.ICloneable },
  getCurrent = System.getCurrent,
  Dispose = emptyFn,
  MoveNext = function (this)
    local index, s = this.index, this.s
    if index <= #s then
      this.current = byte(s, index)
      this.index = index + 1
      return true
    end
    return false
  end
})

local function getEnumerator(this)
  return setmetatable({ s = this, index = 1 }, CharEnumerator)
end

local function getTypeCode()
  return 18
end

local function indexOf(this, value, startIndex, count, comparisonType)
  if value == nil then throw(ArgumentNullException("value")) end
  if comparisonType and (comparisonType < 0 or comparisonType > 5) then throwBadComparison() end
  startIndex, count = checkIndex(this, startIndex, count)
  if type(value) == "number" then value = charText(value) end
  local ignoreCase = comparisonType and comparisonType % 2 ~= 0
  if ignoreCase then
    this, value = foldUpperSameLength(this), foldUpperSameLength(value)
  end
  local i, j = find(this, value, startIndex + 1, true)
  if i then
    local e = startIndex + count
    if j <= e then
      return i - 1
    end
    return - 1
  end
  return -1
end

local function indexOfAny(this, anyOf, startIndex, count)
  if anyOf == nil then throw(ArgumentNullException("anyOf")) end
  startIndex, count = checkIndex(this, startIndex, count)
  local e = startIndex + count
  local texts = charsOf(anyOf)
  local index = -1
  for k = 1, #texts do
    local i, j = find(this, texts[k], startIndex + 1, true)
    if i and j <= e and (index == -1 or i - 1 < index) then
      index = i - 1
    end
  end
  return index
end

local function insert(this, startIndex, value) 
  if value == nil then throw(ArgumentNullException("value")) end
  if startIndex < 0 or startIndex > #this then throw(ArgumentOutOfRangeException("startIndex")) end
  return sub(this, 1, startIndex) .. value .. sub(this, startIndex + 1)
end

-- The count of a search for chars back from startIndex, as .NET checks it; the callers answer -1 for "" first.
local function checkLastIndexOfChars(this, startIndex, count)
  local len = #this
  if not startIndex then
    return len
  end
  if startIndex < 0 or startIndex >= len then
    throw(ArgumentOutOfRangeException("startIndex"))
  end
  if not count then
    return startIndex + 1
  end
  if count < 0 or count - 1 > startIndex then
    throw(ArgumentOutOfRangeException("count"))
  end
  return count
end

-- The index of the last of texts in this from startIndex back over count chars, or -1.
local function lastIndexOfTexts(this, texts, startIndex, count)
  local e = startIndex + 1
  for i = e, e - count + 1, -1 do
    if textAt(this, i, e, texts) > 0 then
      return i - 1
    end
  end
  return -1
end

-- A char (a number) is looked for as LastIndexOf(char) does, and a text as LastIndexOf(string): that one allows a
-- startIndex of the length, finds "" at the end of the range, and in "" finds "" at 0.
local function lastIndexOf(this, value, startIndex, count, comparisonType)
  if value == nil then throw(ArgumentNullException("value")) end
  checkComparison(comparisonType)
  local len = #this
  if type(value) == "number" then
    if len == 0 then
      return -1
    end
    count = checkLastIndexOfChars(this, startIndex, count)
    return lastIndexOfTexts(this, { charText(value) }, startIndex or len - 1, count)
  end
  if not startIndex then
    startIndex, count = len - 1, len
  end
  if len == 0 and (startIndex == -1 or startIndex == 0) then
    return value == "" and 0 or -1
  end
  if startIndex < 0 or startIndex > len then
    throw(ArgumentOutOfRangeException("startIndex"))
  end
  if not count then
    count = startIndex + 1
  end
  if startIndex == len then
    startIndex = startIndex - 1
    if count > 0 then
      count = count - 1
    end
  end
  if count < 0 or startIndex - count + 1 < 0 then
    throw(ArgumentOutOfRangeException("count"))
  end
  if value == "" then
    return startIndex + 1
  end
  if ignoresCase(comparisonType) then
    this, value = foldUpperSameLength(this), foldUpperSameLength(value)
  end
  -- Each match is looked for from one past the last, so that one overlapping it counts.
  local e, n = startIndex + 1, #value
  local index = -1
  local i = find(this, value, e - count + 1, true)
  while i and n - 1 <= e - i do
    index = i - 1
    i = find(this, value, i + 1, true)
  end
  return index
end

local function lastIndexOfAny(this, anyOf, startIndex, count)
  if anyOf == nil then throw(ArgumentNullException("anyOf")) end
  local len = #this
  if len == 0 then
    return -1
  end
  count = checkLastIndexOfChars(this, startIndex, count)
  return lastIndexOfTexts(this, charsOf(anyOf), startIndex or len - 1, count)
end

local function padLeft(this, totalWidth, paddingChar)
  local len = #this;
  if len >= totalWidth then
    return this
  else
    paddingChar = paddingChar or 0x20
    return rep(charText(paddingChar), totalWidth - len) .. this
  end
end

local function padRight(this, totalWidth, paddingChar)
  local len = #this
  if len >= totalWidth then
    return this
  else
    paddingChar = paddingChar or 0x20
    return this .. rep(charText(paddingChar), totalWidth - len)
  end
end

local function remove(this, startIndex, count)
  startIndex, count = checkIndex(this, startIndex, count)
  return sub(this, 1, startIndex) .. sub(this, startIndex + 1 + count)
end

-- (char, char), or (string, string) with a StringComparison or with ignoreCase and a CultureInfo; a null newValue
-- removes oldValue.
local function replace(this, oldValue, newValue, comparison)
  if type(oldValue) == "number" then
    oldValue, newValue = charText(oldValue), charText(newValue)
  else
    if oldValue == nil then throw(ArgumentNullException("oldValue")) end
    if oldValue == "" then throw(ArgumentException("String cannot be of zero length.", "oldValue")) end
    if newValue == nil then newValue = "" end
  end
  checkComparison(comparison)
  local s = this
  if ignoresCase(comparison) then
    s, oldValue = foldUpperSameLength(this), foldUpperSameLength(oldValue)
  end
  local t, count, start = {}, 0, 1
  while true do
    local i = find(s, oldValue, start, true)
    if not i then break end
    t[count + 1] = sub(this, start, i - 1)
    t[count + 2] = newValue
    count = count + 2
    start = i + #oldValue
  end
  if count == 0 then
    return this
  end
  t[count + 1] = sub(this, start)
  return tconcat(t)
end

-- The index in texts of the separator that comes first in s from init; at one place, the first in texts. found keeps
-- where each was found last, so a separator is looked for again only once that place is passed; false is none left.
local function nextSeparator(s, texts, found, init)
  local first
  for k = 1, #texts do
    local i = found[k]
    if i ~= false and (i == nil or i < init) then
      i = find(s, texts[k], init, true) or false
      found[k] = i
    end
    if i and (first == nil or i < found[first]) then
      first = k
    end
  end
  return first
end

-- Adds this from i to j to the entries, trimmed of white space by option 2, and not when it is empty by option 1.
local function addEntry(t, this, i, j, options)
  if options >= 2 then
    i = skipStart(this, i, j, whiteSpace)
    j = skipEnd(this, i, j, whiteSpace)
  end
  if j >= i or options % 2 == 0 then
    t[#t + 1] = sub(this, i, j)
  end
end

-- Split as .NET does it, at each of texts (none splits nothing), into count entries at most.
local function splitAt(this, texts, count, options)
  count = count or 0x7FFFFFFF
  options = options or 0
  if count < 0 then throw(ArgumentOutOfRangeException("count")) end
  if options < 0 or options > 3 then throw(ArgumentException("Value of flags is invalid.", "options")) end
  local t = {}
  local len = #this
  if count <= 1 or len == 0 or #texts == 0 then
    if count ~= 0 then
      addEntry(t, this, 1, len, options)
    end
    return System.arrayFromTable(t, String)
  end
  local found, start = {}, 1
  while #t < count - 1 do
    local k = nextSeparator(this, texts, found, start)
    if not k then break end
    addEntry(t, this, start, found[k] - 1, options)
    start = found[k] + #texts[k]
  end
  -- The last entry is the rest of this; empty entries before it are skipped when they would be dropped.
  if #t == count - 1 and options % 2 == 1 then
    while true do
      local k = nextSeparator(this, texts, found, start)
      if not k then break end
      local i = start
      if options >= 2 then
        i = skipStart(this, i, found[k] - 1, whiteSpace)
      end
      if i < found[k] then break end
      start = found[k] + #texts[k]
    end
  end
  addEntry(t, this, start, len, options)
  return System.arrayFromTable(t, String)
end

-- Split(params char[]) with chars written out, which come one by one, or with a char[] (its null is nil); Split(char[]
-- or string[], [count,] options); or Split(ReadOnlySpan<char>), a span over a string being the string. No separator,
-- or an empty set, is white space; a null or "" in a string[] is left out.
local function split(this, separator, ...)
  if type(separator) == "number" then
    return splitAt(this, charTexts(separator, ...))
  end
  local count, options = ...
  local texts
  if type(separator) == "table" and separator:getLength() > 0 then
    texts = {}
    for i = 0, separator:getLength() - 1 do
      local v = separator:get(i)
      if type(v) == "number" then
        texts[#texts + 1] = charText(v)
      elseif v ~= nil and v ~= "" then
        texts[#texts + 1] = v
      end
    end
  else
    texts = charTexts(separator)
  end
  return splitAt(this, texts, count, options)
end

-- Split(string, [count,] options): a null or "" separator splits nothing (System.xml).
local function splitByText(this, separator, count, options)
  if separator == nil or separator == "" then
    return splitAt(this, {}, count, options)
  end
  return splitAt(this, { separator }, count, options)
end

-- Split(char, [count,] options) (System.xml).
local function splitByChar(this, separator, count, options)
  return splitAt(this, { charText(separator) }, count, options)
end

local function startsWith(this, prefix, comparison)
  this, prefix = prefixArguments(this, prefix, comparison)
  return sub(this, 1, #prefix) == prefix
end

local function substring(this, startIndex, count)
  startIndex, count = checkIndex(this, startIndex, count)
  return sub(this, startIndex + 1, startIndex + count)
end

local function toCharArray(str, startIndex, count)
  startIndex, count = checkIndex(str, startIndex, count)
  local t = {}
  local len = 1
  for i = startIndex + 1, startIndex + count do
    t[len] = byte(str, i)
    len = len + 1
  end
  return System.arrayFromTable(t, System.Char)
end

-- Trim(), Trim(char), Trim(params char[]) with chars written out or a char[], or Trim(ReadOnlySpan<char>); no chars,
-- or an empty set, is white space.
local function trim(this, chars, ...)
  local texts = charTexts(chars, ...)
  local i = skipStart(this, 1, #this, texts)
  return sub(this, i, skipEnd(this, i, #this, texts))
end

local function trimEnd(this, chars, ...)
  return sub(this, 1, skipEnd(this, 1, #this, charTexts(chars, ...)))
end

local function trimStart(this, chars, ...)
  return sub(this, skipStart(this, 1, #this, charTexts(chars, ...)))
end

local function slice(this, start, ...)
  local len = #this
  if start < 0 or start > len then
    throw(ArgumentOutOfRangeException("start"))
  end
  local argsLen = select("#", ...)
  if argsLen == 1 then
    local length = ...
    if length < 0 or start + length > len then
      throw(ArgumentOutOfRangeException("length"))
    end
    return sub(this, start + 1, start + length)
  end
  return sub(this, start + 1)
end

local function toArray(this)
  local t = {}
  for i = 1, #this do
    t[i] = byte(this, i)
  end
  return System.arrayFromTable(t, System.Byte)
end

local function inherits(_, T)
  return { System.IEnumerable_1(System.Char), System.IComparable, System.IComparable_1(T), System.IConvertible, System.IEquatable_1(T), System.ICloneable }
end

-- CR LF, CR, LF, FF, NEL, LS and PS, as .NET reads a line break; the game's is "\n".
local function replaceLineEndings(this, replacement)
  local s = gsub(this, "\r\n", "\n")
  s = gsub(s, "[\r\f]", "\n")
  s = gsub(s, "\194\133", "\n")
  s = gsub(s, "\226\128[\168\169]", "\n")
  if replacement ~= nil and replacement ~= "\n" then
    s = gsub(s, "\n", (gsub(replacement, "%%", "%%%%")))
  end
  return s
end

local Rune = System.defStc("System.Text.Rune", {
  value = 0,
  __ctor__ = function (this, value)
    this.value = value or 0
  end,
  getValue = function (this)
    return this.value
  end,
  getIsAscii = function (this)
    return this.value < 0x80
  end,
  getIsBmp = function (this)
    return this.value < 0x10000
  end,
  getUtf8SequenceLength = function (this)
    local value = this.value
    return value < 0x80 and 1 or value < 0x800 and 2 or value < 0x10000 and 3 or 4
  end,
  getUtf16SequenceLength = function (this)
    return this.value < 0x10000 and 1 or 2
  end,
  ToString = function (this)
    return utf8(this.value)
  end,
  EqualsObj = function (this, other)
    return getmetatable(other) == getmetatable(this) and this.value == other.value
  end,
  GetHashCode = function (this)
    return this.value
  end
})

-- The code point at i of a UTF-8 text and its length in bytes; a byte that starts no letter is U+FFFD.
local function decodeRune(s, i)
  local c = byte(s, i)
  if c < 0x80 then
    return c, 1
  end
  local n, value
  if c >= 0xC2 and c <= 0xDF then
    n, value = 2, c - 0xC0
  elseif c >= 0xE0 and c <= 0xEF then
    n, value = 3, c - 0xE0
  elseif c >= 0xF0 and c <= 0xF4 then
    n, value = 4, c - 0xF0
  else
    return 0xFFFD, 1
  end
  for k = 1, n - 1 do
    local b = byte(s, i + k)
    if b == nil or b < 0x80 or b > 0xBF then
      return 0xFFFD, k
    end
    value = value * 64 + (b - 0x80)
  end
  if (n == 3 and (value < 0x800 or (value >= 0xD800 and value <= 0xDFFF))) or (n == 4 and (value < 0x10000 or value > 0x10FFFF)) then
    return 0xFFFD, n
  end
  return value, n
end

local StringRuneEnumerator
StringRuneEnumerator = System.define("System.Text.StringRuneEnumerator", {
  __genericT__ = Rune,
  GetEnumerator = function (this)
    return setmetatable({ text = this.text, index = 1 }, StringRuneEnumerator)
  end,
  MoveNext = function (this)
    local text, index = this.text, this.index
    if index > #text then
      return false
    end
    local value, n = decodeRune(text, index)
    this.current = Rune(value)
    this.index = index + n
    return true
  end,
  getCurrent = function (this)
    return this.current
  end,
  Dispose = emptyFn
})

local function enumerateRunes(this)
  return setmetatable({ text = this, index = 1 }, StringRuneEnumerator)
end

string.traceback = emptyFn  -- make throw(str) not fail
string.getLength = lengthFn
string.getCount = lengthFn
string.getIsEmpty = function (this) return #this == 0 end
string.get = get
string.Slice = slice
string.ToArray = toArray
string.Compare = compareFull
string.CompareOrdinal = compareOrdinal
string.Concat = concat
string.Copy = System.identityFn
string.Equals = equals
string.Format = format
string.IsNullOrEmpty = isNullOrEmpty
string.IsNullOrWhiteSpace = isNullOrWhiteSpace
string.JoinEnumerable = joinEnumerable
string.JoinParams = joinParams
string.Join = join
string.CompareTo = compare
string.CompareToObj = compareToObj
string.Contains = contains
string.CopyTo = copyTo
string.EndsWith = endsWith
string.EnumerateRunes = enumerateRunes
string.EqualsObj = equalsObj
string.GetEnumerator = getEnumerator
string.GetTypeCode = getTypeCode
string.IndexOf = indexOf
string.IndexOfAny = indexOfAny
string.Insert = insert
-- A Lua string is the same value wherever it is made.
string.Intern = System.identityFn
string.IsInterned = System.identityFn
string.LastIndexOf = lastIndexOf
string.LastIndexOfAny = lastIndexOfAny
string.PadLeft = padLeft
string.PadRight = padRight
string.Remove = remove
string.Replace = replace
string.ReplaceLineEndings = replaceLineEndings
string.Split = split
string.SplitByChar = splitByChar
string.SplitByText = splitByText
string.StartsWith = startsWith
string.Substring = substring
string.ToCharArray = toCharArray
-- The implicit conversion of a text to a ReadOnlySpan<char>; a null text is an empty span.
string.op_Implicit = function (text)
  return System.ReadOnlySpan(System.Char)(text)
end
string.ToLower = toLower
string.ToLowerInvariant = toLower
string.ToString = System.identityFn
string.ToUpper = toUpper
string.ToUpperInvariant = toUpper
string.Trim = trim
string.TrimEnd = trimEnd
string.TrimStart = trimStart

if debugsetmetatable then
  String = string
  String.__genericT__ = System.Char
  String.base = inherits
  System.define("System.String", String)

  debugsetmetatable("", String)
  local Object = System.Object
  local StringMetaTable = setmetatable({ __index = Object, __call = ctor }, Object)
  setmetatable(String, StringMetaTable)
else
  string.__call = ctor
  string.__index = string

  String = getmetatable("")
  String.__genericT__ = System.Char
  -- A string reads its members from string, so LINQ finds its element type there.
  string.__genericT__ = System.Char
  String.base = inherits
  System.define("System.String", String)
  String.__index = string
  setmetatable(String, string)
  setmetatable(string, System.Object)
end
