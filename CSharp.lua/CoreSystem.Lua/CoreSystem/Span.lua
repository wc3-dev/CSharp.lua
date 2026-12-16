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

local Span = {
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
  elseif t == "number" then
    this._array = System.Array(this.__genericT__)(input)
    this._min = 0
    this._max = input - 1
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
    return this._array:get(i)
  end,
  set = function (this, index, value)
    local i = this._min + index
    if i > this._max then
      throw(IndexOutOfRangeException("index"))
    end
    return this._array:set(i, value)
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
    local ctor = System.Span(this.__genericT__)
    return ctor(this._array, newMin, newMax - newMin + 1)
  end,
  ToString = function (this)
    return System.spanToString(this, "Span")
  end,
  ToArray = function (this)
    local T, t = this.__genericT__, {}
    for i = this._min, this._max do
      local v = this._array:get(i)
      if T.class == "S" and type(v) == "table" then
        v = v:__clone__()
      end
      t[#t + 1] = v == nil and System.null or v
    end
    return System.arrayFromTable(t, T)
  end,
  Fill = function (this, value)
    local isStruct = this.__genericT__.class == "S" and type(value) == "table"
    for i = this._min, this._max do
      this._array:set(i, isStruct and value:__clone__() or value)
    end
  end,
  Clear = function (this)
    local T = this.__genericT__
    for i = this._min, this._max do
      this._array:set(i, T:default())
    end
  end,
  ctorArray = function (array)
    local ctor = System.Span(array.__genericT__)
    return ctor(array)    
  end
}

local SpanFn = System.defStc("System.Span", function (T)
  return {
    __genericT__ = T,
    getEmpty = function ()
      return System.Span(T)()
    end
  }
end, Span, 1)

System.Span = SpanFn
