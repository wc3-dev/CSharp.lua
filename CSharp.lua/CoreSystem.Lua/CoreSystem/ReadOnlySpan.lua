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

local throw = System.throw
local ArgumentOutOfRangeException = System.ArgumentOutOfRangeException
local IndexOutOfRangeException = System.IndexOutOfRangeException

-- foreach over a span: its items from the first to the last, read as its indexer reads them.
local SpanEnumerator = {}
SpanEnumerator.__index = SpanEnumerator

function SpanEnumerator.MoveNext(this)
  local index = this.index + 1
  if index < this.length then
    this.index = index
    return true
  end
  return false
end

function SpanEnumerator.getCurrent(this)
  return this.span:get(this.index)
end

local function getEnumerator(this)
  return setmetatable({ span = this, index = -1, length = this:getLength() }, SpanEnumerator)
end

-- The text of a span, as .NET writes it: a span of char is its characters, any other is System.ReadOnlySpan<Int32>[2]. The
-- value may be a span, an array given as one (a span of a whole array is the array) or a string (the same of text).
local function spanToString(this, kind)
  if type(this) == "string" then
    return this
  end
  local T = this.__genericT__
  local n = this.getLength and this:getLength() or 0
  if n < 0 then
    n = 0
  end
  if T == System.Char then
    if n == 0 then
      return ""
    end
    local str = this._str
    if str then
      return str:sub(this._min + 1, this._max + 1)
    end
    local t = {}
    for i = 0, n - 1 do
      t[i + 1] = System.Char.ToString(this:get(i))
    end
    return table.concat(t)
  end
  return "System." .. kind .. "<" .. (T and T.__name__ and T.__name__:match("[^.]*$") or "") .. ">[" .. n .. "]"
end
System.spanToString = spanToString

local ReadOnlySpan = {
  GetEnumerator = getEnumerator,
  __ctor__ = function (this, input, ...)
    local t = type(input)
    if input == nil then
      -- default(Span<T>), Span<T>.Empty and a span of a null array: no items.
      this._array = System.Array(this.__genericT__)(0)
      this._min = 0
      this._max = -1
    elseif t == "table" then
      local argsLen = select("#", ...)
      local maxLength = input:getLength()
      local start, length
      if argsLen == 2 then
        start, length = ...
        if start < 0 or start > maxLength then
          throw(ArgumentOutOfRangeException("start"))
        end
        if length < 0 or start + length > maxLength then
          throw(ArgumentOutOfRangeException("length"))
        end 
      else
        start, length = 0, maxLength
      end
      this._array = input
      this._min = start
      this._max = start + length - 1
    elseif t == "string" then
      local argsLen = select("#", ...)
      local maxLength = #input
      local start, length
      if argsLen == 2 then
        start, length = ...
        if start < 0 or start > maxLength then
          throw(ArgumentOutOfRangeException("start"))
        end
        if length < 0 or start + length > maxLength then
          throw(ArgumentOutOfRangeException("length"))
        end 
      else
        start, length = 0, maxLength
      end
      this._str = input
      this._min = start
      this._max = start + length - 1
    else
      this._array = System.Array(this.__genericT__)(1)
      this._array:set(0, input)
      this._min = 0
      this._max = 0
    end
  end,
  get = function (this, index)
    local i = this._min + index
    if i > this._max then
      throw(IndexOutOfRangeException("index"))
    end
    if this._str then
      return string.byte(this._str, i + 1)
    end
    return this._array:get(i)
  end,
  getIsEmpty = function (this)
    return this:getLength() <= 0
  end,
  getLength = function (this)
    return this._max - this._min + 1
  end,
  Slice = function (this, start, ...)
    local newMin = this._min + start
    -- A start at the end gives an empty span, as on .NET.
    if start < 0 or newMin > this._max + 1 then
      throw(ArgumentOutOfRangeException("start"))
    end

    local newMax
    local argsLen = select("#", ...)
    if argsLen == 1 then
      local length = ...
      newMax = newMin + length - 1
      if length < 0 or newMax > this._max then
        throw(ArgumentOutOfRangeException("length"))
      end
    else
      newMax = this._max
    end
    local ctor = System.ReadOnlySpan(this.__genericT__)
    return ctor(this._str or this._array, newMin, newMax - newMin + 1)
  end,
  ToString = function (this)
    return spanToString(this, "ReadOnlySpan")
  end,
  ToArray = function (this)
    local len = this:getLength()
    local arr = System.Array(this.__genericT__)(len)
    for i = 0, len - 1 do
      arr:set(i, this:get(i))
    end
    return arr
  end,
  ctorArray = function (array)
    if type(array) == "string" then
      return array
    end
    local ctor = System.ReadOnlySpan(array.__genericT__)
    return ctor(array)    
  end
}

local ReadOnlySpanFn = System.defStc("System.ReadOnlySpan", function (T)
  return {
    __genericT__ = T,
    getEmpty = function ()
      return System.ReadOnlySpan(T)()
    end
  }
end, ReadOnlySpan, 1)

System.ReadOnlySpan = ReadOnlySpanFn

-- The implicit conversion of a text to a ReadOnlySpan<char>, which String declares; a null text is an empty span.
string.op_Implicit = function (text)
  return ReadOnlySpanFn(System.Char)(text)
end
