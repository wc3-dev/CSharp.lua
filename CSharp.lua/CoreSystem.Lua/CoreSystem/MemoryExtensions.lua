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
local Span = System.Span
local Array = System.Array

-- Whether Trim of a span takes off c: white space, the char given, or one of a span of chars (an empty one takes off
-- nothing).
local function isTrimmed(c, trimChars)
  if trimChars == nil then
    return c == 32 or (c >= 9 and c <= 13)
  end
  if type(trimChars) == "number" then
    return c == trimChars
  end
  for i = 0, trimChars:getLength() - 1 do
    if trimChars:get(i) == c then
      return true
    end
  end
  return false
end

-- A span of chars (a string, or a span over chars) without trimChars at its start and at its end.
local function trimSpan(span, trimChars, start, finish)
  local first, last = 0, span:getLength() - 1
  if start then
    while first <= last and isTrimmed(span:get(first), trimChars) do
      first = first + 1
    end
  end
  if finish then
    while last >= first and isTrimmed(span:get(last), trimChars) do
      last = last - 1
    end
  end
  if first > last then
    -- A span's Slice refuses a start at its end.
    return last < 0 and span or span:Slice(0, 0)
  end
  return span:Slice(first, last - first + 1)
end

System.MemoryExtensions = {
  Trim = function (span, trimChars)
    return trimSpan(span, trimChars, true, true)
  end,
  TrimStart = function (span, trimChars)
    return trimSpan(span, trimChars, true, false)
  end,
  TrimEnd = function (span, trimChars)
    return trimSpan(span, trimChars, false, true)
  end,
  -- (text or array), and with a start, an Index (a number, negative from the end) or a Range; a type argument may follow.
  AsSpan = function (array, from)
    if type(from) == "table" and getmetatable(from) ~= System.Range then
      from = nil
    end
    if from == nil then
      if type(array) == "string" then
        return array
      end
      local SpanT = Span(array.__genericT__)
      return SpanT(array)
    end
    local length, start, count = #array
    if type(from) == "table" then
      local bounds = from:GetOffsetAndLength(length)
      start, count = bounds[1], bounds[2]
    else
      start = System.Index.GetOffset(from, length)
      count = length - start
    end
    return System.MemoryExtensions.AsBoundedSpan(array, start, count)
  end,
  AsBoundedSpan = function (array, start, length) 
    if type(array) == "string" then
      return array:Slice(start, length)
    end
    local SpanT = Span(array.__genericT__)
    return SpanT(array, start, length)
  end,
  Contains = function (span, value)
    if type(span) == "string" then
      return string.find(span, string.char(value), 1, true) ~= nil
    end
    if span._str then
      return string.find(span._str, string.char(value), span._min + 1, true) ~= nil
    end
    return Array.Contains(span._array, value)
  end,
  SequenceEqual = function (first, second)
    local len = #first
    if len ~= #second then
      return false
    end
    if type(first) == "string" and type(second) == "string" then
      return first == second
    end
    for i = 0, len - 1 do
      if first:get(i) ~= second:get(i) then
        return false
      end
    end
    return true
  end
}
