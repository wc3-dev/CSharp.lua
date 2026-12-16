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

local setmetatable = setmetatable
local getmetatable = getmetatable
local type = type
local pairs  = pairs
local assert = assert
local table = table
local tremove = table.remove
local tconcat = table.concat
local floor = math.floor
local error = error
local select = select
local xpcall = xpcall
local rawget = rawget
local rawset = rawset
local rawequal = rawequal
local tostring = tostring
local string = string
local sfind = string.find
local ssub = string.sub
local debug = debug
local global = _G
local prevSystem = rawget(global, "System")

local emptyFn = function() end
local nilFn = function() return nil end
local falseFn = function() return false end
local trueFn = function() return true end
local identityFn = function(x) return x end
local lengthFn = function (t) return #t end
local zeroFn = function() return 0 end
local oneFn = function() return 1 end
local equals = function(x, y) return x == y end
local getCurrent = function(t) return t.current end
local assembly, metadatas
local System, Object, ValueType

local function new(cls, ...)
  local this = setmetatable({}, cls)
  return this, cls.__ctor__(this, ...)
end

local function throw(e, lv)
  if e == nil then e = System.NullReferenceException() end
  e:traceback(lv)
  error(e)
end

local function xpcallErr(e)
  if e == nil then
    e = System.Exception("script error")
    e:traceback()
  elseif type(e) == "string" then
    -- A member, the length or a call of nil is a null reference; an integer % 0 a division by zero.
    if sfind(e, "attempt to index") or sfind(e, "attempt to get length of a nil value") or sfind(e, "attempt to call a nil value %(local")
      or sfind(e, "attempt to call a nil value %(upvalue") then
      e = System.NullReferenceException(e)
    elseif sfind(e, "attempt to divide by zero") or sfind(e, "attempt to perform 'n%%0'") then
      e = System.DivideByZeroException(e)
    else
      e = System.Exception(e)
    end
    e:traceback()
  end
  return e
end

local function try(tryFn, catch, finally)
  local ok, status, result = xpcall(tryFn, xpcallErr)
  if not ok then
    if catch then
      if finally then
        ok, status, result = xpcall(catch, xpcallErr, status)
      else
        ok, status, result = true, catch(status)
      end
      if ok then
        if status == 1 then
          ok = false
          status = result
        end
      end
    end
  end
  if finally then
    finally()
  end
  if not ok then
    error(status)
  end
  return status, result
end

local function set(className, cls)
  local scope = global
  local starIndex = 1
  while true do
    local pos = sfind(className, "[%.+]", starIndex) or 0
    local name = ssub(className, starIndex, pos -1)
    if pos ~= 0 then
      local t = rawget(scope, name)
      if t == nil then
        if cls then
          t = {}
          rawset(scope, name, t)
        else
          return nil
        end
      end
      scope = t
      starIndex = pos + 1
    else
      if cls then
        local held = rawget(scope, name)
        if held ~= nil then
          -- The table a nested type was set in before its containing type was (Door : Door.IOpen, where IOpen is made first):
          -- the type takes over what it holds.
          assert(type(held) == "table" and rawget(held, "__name__") == nil and cls ~= held, className)
          for k, v in pairs(held) do
            cls[k] = v
          end
        end
        rawset(scope, name, cls)
        return cls
      else
        return rawget(scope, name)
      end
    end
  end
end

-- A value is kept under leafKey of the node its whole argument list leads to, never under the last argument itself: that
-- slot of the node before it is where the longer lists that start with the same arguments pass through, so a list and a
-- longer one (ValueTuple<int, int> and ValueTuple<int, int, string>) would take each other's node for their value.
local leafKey = {}

local function multiKey(t, f, ...)
  local n = select("#", ...)
  if n == 0 then error("1 is nil") end
  for i = 1, n do
    local arg = select(i, ...)
    if not arg then error(i .. " is nil") end
    local k
    if f then
      k = f(arg)
    else
      k = arg
    end
    local tk = t[k]
    if tk == nil then
      tk = {}
      t[k] = tk
    end
    t = tk
  end
  return t, leafKey
end

local function genericName(name, ...)
  local n = select("#", ...)
  local t = { name, "`", n, "[" }
  local count = 5
  local hascomma
  for i = 1, n do
    local cls = select(i, ...)
    if hascomma then
      t[count] = ","
      count = count + 1
    else
      hascomma = true
    end
    t[count] = cls.__name__
    count = count + 1
  end
  t[count] = "]"
  return tconcat(t)
end

local enumMetatable = { class = "E", default = zeroFn, __index = false, interface = false, __call = function (_, v) return v or 0 end }
enumMetatable.__index = enumMetatable

local interfaceMetatable = { class = "I", default = nilFn, __index = false }
interfaceMetatable.__index = interfaceMetatable

local ctorMetatable = { __call = function (ctor, ...) return ctor[1](...) end }

local function applyExtends(cls)
  local extends = cls.base
  if extends then
    if type(extends) == "function" then
      extends = extends(global, cls)
    end
    cls.base = nil
  end
  return extends
end

local function applyMetadata(cls)
  local metadata = cls.__metadata__
  if metadata then
    if metadatas then
      metadatas[#metadatas + 1] = function (global)
        cls.__metadata__ = metadata(global)
      end
    else
      cls.__metadata__ = metadata(global)
    end
  end
end

local function setInterface(cls, interfaces)
  cls.interface = interfaces
  for  i = 1, #interfaces do
    local extern = interfaces[i].extern
    if extern then
      for k, v in pairs(extern) do
        if cls[k] == nil then
          cls[k] = v
        end
      end
    end
  end
end

local function setBase(cls, kind)
  local ctor = cls.__ctor__
  if ctor and type(ctor) == "table" then
    setmetatable(ctor, ctorMetatable)
  end
  local extends = applyExtends(cls)
  applyMetadata(cls)

  cls.__index = cls
  cls.__call = new

  if extends then
    local base = extends[1]
    if not base then error(cls.__name__ .. "'s base is nil") end
    if base.class == "I" then
      setmetatable(cls, kind ~= "S" and Object or ValueType)
      setInterface(cls, extends)
    else
      setmetatable(cls, base)
      if #extends > 1 then
        tremove(extends, 1)
        setInterface(cls, extends)
      end
    end
  else
    setmetatable(cls, kind ~= "S" and Object or ValueType)
  end
end

local function staticCtorSetBase(cls)
  setmetatable(cls, nil)
  local t = cls[cls]
  for k, v in pairs(t) do
    cls[k] = v
  end
  cls[cls] = nil
  local kind = cls.class
  cls.class = nil
  setBase(cls, kind)
  cls:static()
  cls.static = nil
end

local staticCtorMetatable = {
  __index = function(cls, key)
    staticCtorSetBase(cls)
    return cls[key]
  end,
  __newindex = function(cls, key, value)
    staticCtorSetBase(cls)
    cls[key] = value
  end,
  __call = function(cls, ...)
    staticCtorSetBase(cls)
    return new(cls, ...)
  end
}

local function setHasStaticCtor(cls, kind)
  local name = cls.__name__
  cls.__name__ = nil
  local t = {}
  for k, v in pairs(cls) do
    t[k] = v
    cls[k] = nil
  end
  cls[cls] = t
  cls.__name__ = name
  cls.class = kind
  cls.__call = new
  cls.__index = cls
  setmetatable(cls, staticCtorMetatable)
end

local function defCore(name, kind, cls, generic)
  cls = cls or {}
  cls.__name__ = name
  -- A type the compiler named otherwise in Lua (class __index is __index_) shows its own name, which it keeps in __shown__.
  local shown = cls.__shown__
  if shown then
    cls.__shown__ = nil
    cls.__name__ = shown
  end
  cls.__assembly__ = assembly
  if not generic then
    set(name, cls)
  end
  if kind == "C" or kind == "S" then
    if cls.static == nil then
      setBase(cls, kind)
    else
      setHasStaticCtor(cls, kind)
    end
  elseif kind == "I" then
    local extends = applyExtends(cls)
    if extends then
      cls.interface = extends
    end
    applyMetadata(cls)
    setmetatable(cls, interfaceMetatable)
  elseif kind == "E" then
    applyMetadata(cls)
    setmetatable(cls, enumMetatable)
  else
    assert(false, kind)
  end
  return cls
end

local genericClassKey = {}
local function getGenericClass(cls)
  return cls[genericClassKey]
end

local function getDefGenericClass(name, kind, generic, genericArgumentCount)
  local genericClass, genericBaseName
  if generic then
    generic.__index = generic
    generic.__call = new
    genericClass = generic
  else
    genericClass = {}
  end
  genericClass[genericClassKey] = genericClass
  if kind == 'I' then
    genericClass.class = 'I'
  end
  local _, i = name:find('.*_')
  if i then
    genericBaseName = name:sub(1, i - 1)
    genericArgumentCount = name:sub(i + 1, i + 1)
  else
    genericBaseName = name
    if not genericArgumentCount then error(name .. ' has not pass genericArgumentCount') end
  end
  genericClass.__name__ = genericBaseName .. '`' .. genericArgumentCount
  return genericClass, genericBaseName
end

local function defGeneric(name, kind, cls, generic, ...)
  local genericClass, genericBaseName = getDefGenericClass(name, kind, generic, ...)
  local mt = {}
  local fn = function(_, ...)
    local gt, gk = multiKey(mt, nil, ...)
    local t = gt[gk]
    if t == nil then
      local class, super  = cls(...)
      t = class or {}
      t[genericClassKey] = genericClass
      -- The generic types the class names with its type parameters (Pool<T> for its nested Slot, and Slot for Pool), which
      -- it sets once it is kept: made while it was made, one that names it back made it anew without end.
      local imports = t.__imports__
      t.__imports__ = nil
      -- Kept before its base list is read, which may name it: Money<T> : IEquatable<Money<T>>, a generic record.
      gt[gk] = t
      defCore(genericName(genericBaseName, ...), kind, t, true)
      if generic then
        setmetatable(t, super or generic)
      end
      if imports then
        imports()
      end
    end
    return t
  end

  local base = kind ~= "S" and Object or ValueType
  local caller = setmetatable({ __call = fn, __index = base }, base)
  return set(name, setmetatable(genericClass, caller))
end

local function def(name, kind, cls, ...)
  if type(cls) == "function" then
    return defGeneric(name, kind, cls, ...)
  else
    return defCore(name, kind, cls, ...)
  end
end

local function defCls(name, cls, ...)
  return def(name, "C", cls, ...)
end

local function defInf(name, cls, ...)
  return def(name, "I", cls, ...)
end

local function defStc(name, cls, ...)
  return def(name, "S", cls, ...)
end

local function defEnum(name, cls)
  return def(name, "E", cls)
end

local function defArray(name, cls, Array, MultiArray)
  Array.__index = Array
  MultiArray.__index =  MultiArray
  setmetatable(MultiArray, Array)

  local mt = {}
  local function create(Array, T)
    local ArrayT = mt[T]
    if ArrayT == nil then
      ArrayT = defCore(T.__name__ .. "[]", "C", cls(T), true)
      setmetatable(ArrayT, Array)
      mt[T] = ArrayT
    end
    return ArrayT
  end

  local mtMulti = {}
  local function createMulti(MultiArray, T, dimension)
    local gt, gk = multiKey(mtMulti, nil, T, dimension)
    local ArrayT = gt[gk]
    if ArrayT == nil then
      local name = T.__name__ .. "[" .. (","):rep(dimension - 1) .. "]"
      ArrayT = defCore(name, "C", cls(T), true)
      setmetatable(ArrayT, MultiArray)
      gt[gk] = ArrayT
    end
    return ArrayT
  end

  return set(name, setmetatable(Array, {
    __index = Object,
    __call = function (Array, T, dimension)
      if not dimension then
        return create(Array, T)
      else
        return createMulti(MultiArray, T, dimension)
      end
    end
  }))
end

-- Warcraft III's Lua gives math.ceil(0.0) and math.ceil(-0.0) as 1, so the ceiling is taken from floor
local function ceil(num)
  return -floor(-num)
end

local function trunc(num)
  return num >= 0 and floor(num) or ceil(num)
end

local function when(f, ...)
  local ok, r = pcall(f, ...)
  return ok and r
end

System = {
  emptyFn = emptyFn,
  falseFn = falseFn,
  trueFn = trueFn,
  identityFn = identityFn,
  lengthFn = lengthFn,
  nilFn = nilFn,
  zeroFn = zeroFn,
  oneFn = oneFn,
  equals = equals,
  getCurrent = getCurrent,
  try = try,
  when = when,
  throw = throw,
  getClass = set,
  multiKey = multiKey,
  getGenericClass = getGenericClass,
  define = defCls,
  defInf = defInf,
  defStc = defStc,
  defEnum = defEnum,
  defArray = defArray,
  enumMetatable = enumMetatable,
  trunc = trunc,
  ceil = ceil,
  global = global
}
if prevSystem then
  setmetatable(System, { __index = prevSystem })
end
global.System = System

local debugsetmetatable = debug and debug.setmetatable
System.debugsetmetatable = debugsetmetatable

local _, _, version = sfind(_VERSION, "^Lua (.*)$")
version = tonumber(version)
System.luaVersion = version

--[[if version < 5.3 then
  local bnot, band, bor, xor, sl, sr
  local bit = rawget(global, "bit")
  if not bit then
    local b32 = rawget(global, "bit32")
    if not b32 then
      local ok, b = pcall(require, "bit")
      if ok then
        bit = b
      end
    else
      bit = b32
    end
  end
  local sar
  if bit then
    bnot, band, bor, xor, sl, sr, sar = bit.bnot, bit.band, bit.bor, bit.bxor, bit.lshift, bit.rshift, bit.arshift
  else
    local function disable()
      throw(System.NotSupportedException("bit operation is not enabled."))
    end
    bnot, band, bor, xor, sl, sr, sar = disable, disable, disable, disable, disable, disable, disable
  end

  System.bnot = bnot
  System.band = band
  System.bor = bor
  System.xor = xor
  System.sl = sl
  System.sr = sr
  System.sar = sar
  -- C#'s >>> of an int: bit's rshift shifts 32 bits in zeros.
  System.srl = sr

  function System.div(x, y)
    if y == 0 then throw(System.DivideByZeroException(), 1) end
    return trunc(x / y)
  end

  function System.mod(x, y)
    if y == 0 then throw(System.DivideByZeroException(), 1) end
    local v = x % y
    if v ~= 0 and x * y < 0 then
      return v - y
    end
    return v
  end

  function System.modf(x, y)
    local v = x % y
    if v ~= 0 and x * y < 0 then
      return v - y
    end
    return v
  end

  function System.toUInt(v, max, mask, checked)
    if v >= 0 and v <= max then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    return band(v, mask)
  end

  function System.ToUInt(v, max, mask, checked)
    v = trunc(v)
    if v >= 0 and v <= max then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    if v < -2147483648 or v > 2147483647 then
      return 0
    end
    return band(v, mask)
  end

  local function toInt(v, mask, umask)
    v = band(v, mask)
    local uv = band(v, umask)
    if uv ~= v then
      v = xor(uv - 1, umask)
      if uv ~= 0 then
        v = -v
      end
    end
    return v
  end

  function System.toInt(v, min, max, mask, umask, checked)
    if v >= min and v <= max then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    return toInt(v, mask, umask)
  end

  function System.ToInt(v, min, max, mask, umask, checked)
    v = trunc(v)
    if v >= min and v <= max then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    if v < -2147483648 or v > 2147483647 then
      return 0
    end
    return toInt(v, mask, umask)
  end

  local function toUInt32(v)
    if v <= -2251799813685248 or v >= 2251799813685248 then  -- 2 ^ 51, Lua BitOp used 51 and 52
      throw(System.InvalidCastException())
    end
    v = band(v, 0xffffffff)
    local uv = band(v, 0x7fffffff)
    if uv ~= v then
      return uv + 0x80000000
    end
    return v
  end

  function System.toUInt32(v, checked)
    if v >= 0 and v <= 4294967295 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    return toUInt32(v)
  end

  function System.ToUInt32(v, checked)
    v = trunc(v)
    if v >= 0 and v <= 4294967295 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    return toUInt32(v)
  end

  function System.toInt32(v, checked)
    if v >= -2147483648 and v <= 2147483647 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    if v <= -2251799813685248 or v >= 2251799813685248 then  -- 2 ^ 51, Lua BitOp used 51 and 52
      throw(System.InvalidCastException())
    end
    return band(v, 0xffffffff)
  end

  function System.toInt64(v, checked)
    if v >= (-9223372036854775807 - 1) and v <= 9223372036854775807 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    throw(System.InvalidCastException()) -- 2 ^ 51, Lua BitOp used 51 and 52
  end

  function System.toUInt64(v, checked)
    if v >= 0 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    if v >= -2147483648 then
      return band(v, 0x7fffffff) + 0xffffffff80000000
    end
    throw(System.InvalidCastException())
  end

  function System.ToUInt64(v, checked)
    v = trunc(v)
    if v >= 0 and v <= 18446744073709551615 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    if v >= -2147483648 and v <= 2147483647 then
      v = band(v, 0xffffffff)
      local uv = band(v, 0x7fffffff)
      if uv ~= v then
        return uv + 0xffffffff80000000
      end
      return v
    end
    throw(System.InvalidCastException())
  end

  if table.pack == nil then
    table.pack = function(...)
      return { n = select("#", ...), ... }
    end
  end

  if table.unpack == nil then
    table.unpack = assert(unpack)
  end

  if table.move == nil then
    table.move = function(a1, f, e, t, a2)
      if a2 == nil then a2 = a1 end
      if t > f then
        t = e - f + t
        while e >= f do
          a2[t] = a1[e]
          t = t - 1
          e = e - 1
        end
      else
        while f <= e do
          a2[t] = a1[f]
          t = t + 1
          f = f + 1
        end
      end
    end
  end
else
  load[[]]
  local System = System
  local throw = System.throw
  local trunc = System.trunc

  function System.bnot(x) return ~x end
  function System.band(x, y) return x & y end
  function System.bor(x, y) return x | y end
  function System.xor(x, y) return x ~ y end
  function System.sl(x, y) return x << y end
  function System.sr(x, y) return x >> y end
  -- C#'s >> of an int keeps its sign, where Lua's shifts in zeros, and takes its count mod 32.
  function System.sar(x, y)
    y = y & 31
    if x >= 0 then
      return x >> y
    end
    return ~(~x >> y)
  end
  -- C#'s >>> of an int shifts the low 32 bits in zeros from bit 31, its count mod 32. Only a count of 0 leaves bit 31 set,
  -- which is the int's sign. In the game's 32-bit Lua the mask is -1 and the sum below never happens.
  function System.srl(x, y)
    local v = (x & 0xFFFFFFFF) >> (y & 31)
    if v > 0x7FFFFFFF then
      return v - 0x100000000
    end
    return v
  end
  function System.div(x, y) if x ~ y < 0 then return -(-x // y) end return x // y end

  function System.mod(x, y)
    local v = x % y
    if v ~= 0 and 1.0 * x * y < 0 then
      return v - y
    end
    return v
  end

  function System.modf(x, y)
    local v = x % y
    if v ~= 0 and x * y < 0 then
      return v - y
    end
    return v
  end

  local function toUInt(v, max, mask, checked)
    if v >= 0 and v <= max then
      return v
    end
    if checked then
      throw(System.OverflowException(), 2)
    end
    return v & mask
  end
  System.toUInt = toUInt

  function System.ToUInt(v, max, mask, checked)
    v = trunc(v)
    if v >= 0 and v <= max then
      return v
    end
    if checked then
      throw(System.OverflowException(), 2)
    end
    if v < -2147483648 or v > 2147483647 then
      return 0
    end
    return v & mask
  end

  local function toSingedInt(v, mask, umask)
    v = v & mask
    local uv = v & umask
    if uv ~= v then
      v = (uv - 1) ~ umask
      if uv ~= 0 then
        v = -v
      end
    end
    return v
  end

  local function toInt(v, min, max, mask, umask, checked)
    if v >= min and v <= max then
      return v
    end
    if checked then
      throw(System.OverflowException(), 2)
    end
    return toSingedInt(v, mask, umask)
  end
  System.toInt = toInt

  function System.ToInt(v, min, max, mask, umask, checked)
    v = trunc(v)
    if v >= min and v <= max then
      return v
    end
    if checked then
      throw(System.OverflowException(), 2)
    end
    if v < -2147483648 or v > 2147483647 then
      return 0
    end
    return toSingedInt(v, mask, umask)
  end

  function System.toUInt32(v, checked)
    return toUInt(v, 4294967295, 0xffffffff, checked)
  end

  function System.ToUInt32(v, checked)
    v = trunc(v)
    if v >= 0 and v <= 4294967295 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    return v & 0xffffffff
  end

  function System.toInt32(v, checked)
    return toInt(v, -2147483648, 2147483647, 0xffffffff, 0x7fffffff, checked)
  end

  function System.toInt64(v, checked)
    return toInt(v, (-9223372036854775807 - 1), 9223372036854775807, 0xffffffffffffffff, 0x7fffffffffffffff, checked)
  end

  function System.toUInt64(v, checked)
    if v >= 0 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    return (v & 0x7fffffffffffffff) + 0x8000000000000000
  end

  function System.ToUInt64(v, checked)
    v = trunc(v)
    if v >= 0 and v <= 18446744073709551615 then
      return v
    end
    if checked then
      throw(System.OverflowException(), 1)
    end
    v = v & 0xffffffffffffffff
    local uv = v & 0x7fffffffffffffff
    if uv ~= v then
      return uv + 0x8000000000000000
    end
    return v
  end

--  ]]()
--end

local toUInt = System.toUInt
local toInt = System.toInt
local ToUInt = System.ToUInt
local ToInt = System.ToInt

-- checked arithmetic of ints: an overflow throws both when the result is outside an int's range (64-bit integers) and
-- when its sign shows a 32-bit wrap (the game's Lua, whose integers wrap at 32 bits).
local function checkedOverflow()
  throw(System.OverflowException(), 2)
end

-- x / -1 and x % -1 with the constant -1 written: .NET throws OverflowException for the least int (or long), also unchecked;
-- for any other the result is -x (written 0 - x, which gives 0 for a float 0, not -0) and 0. A division by a -1 held in a variable is System.div's.
local leastLong = math.mininteger or -2.0 ^ 63

function System.divMinusOne32(x)
  if x == -2147483648 then throw(System.OverflowException(), 2) end
  return 0 - x
end

function System.divMinusOne64(x)
  if x == leastLong then throw(System.OverflowException(), 2) end
  return 0 - x
end

function System.modMinusOne32(x)
  if x == -2147483648 then throw(System.OverflowException(), 2) end
  return 0
end

function System.modMinusOne64(x)
  if x == leastLong then throw(System.OverflowException(), 2) end
  return 0
end

function System.checkedAdd(a, b)
  local r = a + b
  if r > 2147483647 or r < -2147483648 or ((a ~ r) & (b ~ r)) < 0 then
    checkedOverflow()
  end
  return r
end

function System.checkedSub(a, b)
  local r = a - b
  if r > 2147483647 or r < -2147483648 or ((a ~ b) & (a ~ r)) < 0 then
    checkedOverflow()
  end
  return r
end

function System.checkedMul(a, b)
  local r = a * b
  if r > 2147483647 or r < -2147483648 or (a ~= 0 and (r // a ~= b or (a == -1 and b == -2147483648))) then
    checkedOverflow()
  end
  return r
end

function System.checkedNeg(a)
  if a == -2147483648 then
    checkedOverflow()
  end
  return -a
end

function System.toByte(v, checked)
  return toUInt(v, 255, 0xff, checked)
end

function System.toSByte(v, checked)
  return toInt(v, -128, 127, 0xff, 0x7f, checked)
end

function System.toInt16(v, checked)
  return toInt(v, -32768, 32767, 0xffff, 0x7fff, checked)
end

function System.toUInt16(v, checked)
  return toUInt(v, 65535, 0xffff, checked)
end

function System.ToByte(v, checked)
  return ToUInt(v, 255, 0xff, checked)
end

function System.ToSByte(v, checked)
  return ToInt(v, -128, 127, 0xff, 0x7f, checked)
end

function System.ToInt16(v, checked)
  return ToInt(v, -32768, 32767, 0xffff, 0x7fff, checked)
end

function System.ToUInt16(v, checked)
  return ToUInt(v, 65535, 0xffff, checked)
end

function System.ToInt32(v, checked)
  v = trunc(v)
  if v >= -2147483648 and v <= 2147483647 then
    return v
  end
  if checked then
    throw(System.OverflowException(), 1)
  end
  return (-2147483647 - 1)
end

function System.ToInt64(v, checked)
  v = trunc(v)
  if v >= (-9223372036854775807 - 1) and v <= 9223372036854775807 then
    return v
  end
  if checked then
    throw(System.OverflowException(), 1)
  end
  return (-9223372036854775807 - 1)
end

function System.ToSingle(v, checked)
  if v >= -3.40282347E+38 and v <= 3.40282347E+38 then
    return v
  end
  if checked then
    throw(System.OverflowException(), 1)
  end
  if v > 0 then
    return 1 / 0
  else
    return -1 / 0
  end
end

function System.using(t, f)
  local dispose = t and t.Dispose
  if dispose ~= nil then
    local ok, status, ret = xpcall(f, xpcallErr, t)
    dispose(t)
    if not ok then
      error(status)
    end
    return status, ret
  else
    return f(t)
  end
end

function System.usingX(f, ...)
  local ok, status, ret = xpcall(f, xpcallErr, ...)
  for i = select("#", ...), 1, -1 do
    local t = select(i, ...)
    if t ~= nil then
      local dispose = t.Dispose
      if dispose ~= nil then
        local disposed, e = xpcall(dispose, xpcallErr, t)
        if not disposed then
          ok, status = false, e
        end
      end
    end
  end
  if not ok then
    error(status)
  end
  return status, ret
end

function System.apply(t, f)
  f(t)
  return t
end

function System.default(T)
  return T:default()
end

function System.property(name, onlyget)
  local function g(this)
    return this[name]
  end
  if onlyget then
    return g
  end
  local function s(this, v)
    this[name] = v
  end
  return g, s
end

function System.new(cls, index, ...)
  local this = setmetatable({}, cls)
  return this, cls.__ctor__[index](this, ...)
end

function System.base(this)
  return getmetatable(getmetatable(this))
end

local equalsObj, compareObj, toString
if debugsetmetatable then
  equalsObj = function (x, y)
    if x == y then
      return true
    end
    if x == nil or y == nil then
      return false
    end
    local ix = x.EqualsObj
    if ix ~= nil then
      return ix(x, y)
    end
    local iy = y.EqualsObj
    if iy ~= nil then
      return iy(y, x)
    end
    return false
  end

  compareObj = function (a, b)
    if a == b then return 0 end
    if a == nil then return -1 end
    if b == nil then return 1 end
    local ia = a.CompareToObj
    if ia ~= nil then
      return ia(a, b)
    end
    local ib = b.CompareToObj
    if ib ~= nil then
      return -ib(b, a)
    end
    throw(System.ArgumentException("Argument_ImplementIComparable"))
  end

  toString = function (t, f, a)
    local s = t ~= nil and t:ToString(f) or ""
    if a then
      return ("%" .. a .. "s"):format(s)
    end
    return s
  end

  debugsetmetatable(nil, {
    __concat = function(a, b)
      if a == nil then
        if b == nil then
          return ""
        else
          return b
        end
      else
        return a
      end
    end,
    __add = function (a, b)
      if a == nil then
        if b == nil or type(b) == "number" then
          return nil
        end
        return b
      end
      return nil
    end,
    __sub = nilFn,
    __mul = nilFn,
    __div = nilFn,
    __mod = nilFn,
    __unm = nilFn,
    __lt = falseFn,
    __le = falseFn,

    -- lua 5.3
    __idiv = nilFn,
    __band = nilFn,
    __bor = nilFn,
    __bxor = nilFn,
    __bnot = nilFn,
    __shl = nilFn,
    __shr = nilFn,
  })
else
  equalsObj = function (x, y)
    if x == y then
      return true
    end
    if x == nil or y == nil then
      return false
    end
    local t = type(x)
    if t == "table" then
      local ix = x.EqualsObj
      if ix ~= nil then
        return ix(x, y)
      end
    elseif t == "number" then
      return System.Number.EqualsObj(x, y)
    end
    t = type(y)
    if t == "table" then
      local iy = y.EqualsObj
      if iy ~= nil then
        return iy(y, x)
      end
    end
    return false
  end

  compareObj = function (a, b)
    if a == b then return 0 end
    if a == nil then return -1 end
    if b == nil then return 1 end
    local t = type(a)
    if t == "number" then
      return System.Number.CompareToObj(a, b)
    elseif t == "boolean" then
      return System.Boolean.CompareToObj(a, b)
    else
      local ia = a.CompareToObj
      if ia ~= nil then
        return ia(a, b)
      end
    end
    t = type(b)
    if t == "number" then
      return -System.Number.CompareToObj(b, a)
    elseif t == "boolean" then
      return -System.Boolean.CompareToObj(a, b)
    else
      local ib = b.CompareToObj
      if ib ~= nil then
        return -ib(b, a)
      end
    end
    throw(System.ArgumentException("Argument_ImplementIComparable"))
  end

  toString = function (obj, f, a)
    local s
    if obj ~= nil then
      local t = type(obj)
      if t == "number" then
        if f then
          s = System.Number.ToString(obj, f)
        else
          -- Number.lua writes a whole float as 4, not 4.0, and NaN and the infinities as .NET does.
          s = System.Number.ToString(obj)
        end
      elseif t == "table" then
        s = obj:ToString(f)
      elseif t == "boolean" then
        s = obj and "True" or "False"
      elseif t == "function" then
        s = "System.Delegate"
      else
        s = tostring(obj)
      end
    else
      s = ""
    end
    if a then
      return ("%" .. a .. "s"):format(s)
    end
    return s
  end
end

local addr
if version <= 5.1 then
  addr = function (t, i)
    return ssub(tostring(t), i or 8) + 0
  end
else
  addr = function (t, i)
    return tonumber("0x" .. ssub(tostring(t), i or 8))
  end
end

local function hash(v)
  if v == nil then return 0 end
  local t = type(v)
  if t == "number" then
    if v % 1 == 0 and v >= -2147483648 and v <= 2147483647 then
      return v
    end
    local s = tostring(v)
    return s:GetHashCode()
 elseif t == "string" then
    local c = 0
    for i = 1, #v do
      local b = v:byte(i)
      c = 31 * c + b
      c = System.toInt32(c)
    end
    return c
  elseif t == "boolean" then
    return v and 1 or 0
  elseif t == "function" then
    return addr(v, 11)
  end
  return addr(v)
end

local function hashObj(obj)
  if obj == nil then return 0 end
  local t = type(obj)
  if t == "table" then
    return obj:GetHashCode()
  end
  return hash(obj)
end

System.hasHash = function (t)
  return t.GetHashCode ~= hash
end

System.equalsObj = equalsObj
System.compareObj = compareObj
System.hash = hash
System.hashObj = hashObj
System.toString = toString

Object = defCls("System.Object", {
  __call = new,
  __ctor__ = emptyFn,
  default = nilFn,
  class = "C",
  EqualsObj = equals,
  ReferenceEquals = rawequal,
  GetHashCode = hash,
  EqualsStatic = equalsObj,
  GetType = false,
  ToString = function(this) return this.__name__ end
})
setmetatable(Object, { __call = new })

ValueType = defCls("System.ValueType", {
  class = "S",
  default = function(T)
    return T()
  end,
  __clone__ = function(this)
    if type(this) == "table" then
      local cls = getmetatable(this)
      local t = {}
      for k, v in pairs(this) do
        if type(v) == "table" and v.class == "S" then
          t[k] = v:__clone__()
        else
          t[k] = v
        end
      end
      return setmetatable(t, cls)
    end
    return this
  end,
  __copy__ = function (this, obj)
    for k, v in pairs(obj) do
      if type(v) == "table" and v.class == "S" then
        this[k] = v:__clone__()
      else
        this[k] = v
      end
    end
    for k, v in pairs(this) do
      if v ~= nil and rawget(obj, k) == nil then
        this[k] = nil
      end
    end
  end,
  EqualsObj = function (this, obj)
    if this == obj then return true end
    if getmetatable(this) ~= getmetatable(obj) then return false end
    for k, v in pairs(this) do
      if not equalsObj(v, obj[k]) then
        return false
      end
    end
    return true
  end,
  GetHashCode = function (this)
    local c = 17
    for _, v in pairs(this) do
      c = c * 31 + hash(v)
      c = System.toInt32(c)
    end
    return c
  end
})

-- A char or an enum given as an object to a method that writes it as text (String.Format, Console.WriteLine,
-- StringBuilder.Append...): in Lua both are numbers, so the box keeps what ToString needs.
local CharText = {
  ToString = function (this)
    return System.Char.ToString(this[1])  -- a char from 256 up is its UTF-8 (String.lua)
  end
}
CharText.__index = CharText

local EnumText = {
  ToString = function (this, format)
    return System.EnumToString(this[1], this[2], format)
  end
}
EnumText.__index = EnumText

function System.charText(c)
  if c == nil then return nil end
  return setmetatable({ c }, CharText)
end

function System.enumText(value, T)
  if value == nil then return nil end
  return setmetatable({ value, T }, EnumText)
end

local AnonymousType
AnonymousType = defCls("System.AnonymousType", {
  -- For with, which copies the object and sets the members it names.
  __clone__ = function (this)
    local t = {}
    for k, v in pairs(this) do
      t[k] = v
    end
    return setmetatable(t, getmetatable(this))
  end,
  -- { X = 1, Name = bob }: the members in the order written, which the shape of the object keeps; a char or an enum is
  -- a number in the table and is written as its letter or name.
  ToString = function (this)
    local shape = getmetatable(this)
    local names, shown, kinds = shape.__shapeNames__, shape.__shapeShown__, shape.__shapeKinds__
    if names == nil then return "System.AnonymousType" end
    if #names == 0 then return "{ }" end
    local t = {}
    for i = 1, #names do
      local v = this[names[i]]
      local kind = kinds[i]
      local s
      if v == nil then
        s = ""
      elseif kind == true then
        s = System.Char.ToString(v)
      elseif kind then
        s = System.EnumToString(v, kind)
      else
        s = toString(v)
      end
      t[i] = shown[i] .. " = " .. s
    end
    return "{ " .. table.concat(t, ", ") .. " }"
  end,
  EqualsObj = function (this, obj)
    if getmetatable(obj) ~= getmetatable(this) then return false end
    for k, v in pairs(this) do
      if not equalsObj(v, obj[k]) then
        return false
      end
    end
    return true
  end,
  -- Equal objects give equal codes, as Distinct, GroupBy and a Dictionary need: each member's code is added, so the
  -- order pairs gives them in does not count.
  GetHashCode = function (this)
    local h = 0
    for k, v in pairs(this) do
      h = System.toInt32(h + hash(k) * 31 + hashObj(v))
    end
    return h
  end
})

-- One shape for each list of member names the code writes ("X,C:c,Col:e"), made when the first object of it is, with the
-- enum types given after the names in the order of their members.
local anonymousShapes = {}

local function anonymousShape(text, ...)
  local names, shown, kinds = {}, {}, {}
  local enums, e = { ... }, 0
  for item in text:gmatch("[^,]+") do
    local body, kind = item:match("^([^:]*):(.*)$")
    if body then
      item = body
    end
    local key, name = item:match("^([^=]*)=(.*)$")
    local n = #names + 1
    names[n] = key or item
    shown[n] = name or key or item
    if kind == "c" then
      kinds[n] = true
    elseif kind then
      e = e + 1
      kinds[n] = enums[e]
    end
  end
  local shape = setmetatable({ __shapeNames__ = names, __shapeShown__ = shown, __shapeKinds__ = kinds }, AnonymousType)
  shape.__index = shape
  anonymousShapes[text] = shape
  return shape
end

local function anonymousTypeCreate(T, t, text, ...)
  if text == nil then
    return setmetatable(t, T)
  end
  return setmetatable(t, anonymousShapes[text] or anonymousShape(text, ...))
end

local anonymousTypeMetaTable = setmetatable({ __index = Object, __call = anonymousTypeCreate }, Object)
setmetatable(AnonymousType, anonymousTypeMetaTable)

local pack, unpack = table.pack, table.unpack

local function tupleDeconstruct(t)
  return unpack(t, 1, t.n)
end

local function tupleEquals(t, other)
  for i = 1, t.n do
    if not equalsObj(t[i], other[i]) then
      return false
    end
  end
  return true
end

local function tupleEqualsObj(t, obj)
  if getmetatable(obj) ~= getmetatable(t) or t.n ~= obj.n then
    return false
  end
  return tupleEquals(t, obj)
end

local function tupleCompareTo(t, other)
  for i = 1, t.n do
    local v = compareObj(t[i], other[i])
    if v ~= 0 then
      return v
    end
  end
  return 0
end

local function tupleCompareToObj(t, obj)
  if obj == nil then return 1 end
  if getmetatable(obj) ~= getmetatable(t) or t.n ~= obj.n then
    throw(System.ArgumentException())
  end
  return tupleCompareTo(t, obj)
end

-- Each item as the rest of the core writes values as text, which needs no methods on numbers or booleans; a char is a
-- number, written as its character by the item's type.
local function tupleToString(t)
  local types = getmetatable(t).__genericT__
  local a = { "(" }
  local count = 2
  for i = 1, t.n do
    if i ~= 1 then
      a[count] = ", "
      count = count + 1
    end
    local v = t[i]
    if v ~= nil then
      if types and types[i] == System.Char then
        a[count] = System.Char.ToString(v)
      else
        a[count] = toString(v)
      end
      count = count + 1
    end
  end
  a[count] = ")"
  return tconcat(a)
end

local function tupleLength(t)
  return t.n
end

local function tupleGet(t, index)
  if index < 0 or index >= t.n then
    throw(System.IndexOutOfRangeException())
  end
  return t[index + 1]
end

local function tupleGetRest(t)
  return t[8]
end

local function tupleCreate(T, ...)
  return setmetatable(pack(...), T)
end

local Tuple = defCls("System.Tuple", {
  Deconstruct = tupleDeconstruct,
  ToString = tupleToString,
  EqualsObj = tupleEqualsObj,
  CompareToObj = tupleCompareToObj,
  getLength = tupleLength,
  get = tupleGet,
  getRest = tupleGetRest
})
local tupleMetaTable = setmetatable({ __index  = Object, __call = tupleCreate }, Object)
setmetatable(Tuple, tupleMetaTable)

local ValueTuple = {
  Deconstruct = tupleDeconstruct,
  ToString = tupleToString,
  Equals = tupleEquals,
  EqualsObj = tupleEqualsObj,
  CompareTo = tupleCompareTo,
  CompareToObj = tupleCompareToObj,
  getLength = tupleLength,
  get = tupleGet,
  default = function (T)
    local genericT = T.__genericT__
    local t, n = {}, #genericT
    for i = 1, n do
      t[i] = genericT[i]:default()
    end
    t.n = n
    return setmetatable(t, T)
  end
}

local ValueTupleFn = defStc("System.ValueTuple", function (...)
  return {
    __eq = tupleEquals,
    __genericT__ = { ... },
  }
end, ValueTuple, '')
ValueTuple.__call = tupleCreate
System.ValueTuple = ValueTupleFn

-- rawequal: == on two records is this function, so it would call itself without end.
local function recordEquals(t, other)
  if rawequal(t, other) then return true end
  if getmetatable(t) == getmetatable(other) then
    for k, v in pairs(t) do
      if not equalsObj(v, other[k]) then
        return false
      end
    end
    return true
  end
  return false
end

local function recordNotEquals(t, other)
  return not recordEquals(t, other)
end

-- A member's value: a field or auto-property is a key of the record, a property with a body its get method.
local function recordMember(this, k)
  local v = this[k]
  if v == nil then
    local get = this["get" .. k]
    if type(get) == "function" then
      v = get(this)
    end
  end
  return v
end

-- A member the compiler gave another name in Lua (base1 for base) is shown by its C# name, which a record that has such a
-- member lists in __memberNames__, in the order of __members__.
local function recordMemberNames(this, p)
  local names = this.__memberNames__
  return names and pack(names()) or p
end

-- A member's text: a char or an enum is a number in Lua, so a record that has one lists the kinds of its members in
-- __memberKinds__ (true for a char, the enum for an enum, false for the rest), in the order of __members__.
local function recordMemberKinds(this)
  local kinds = this.__memberKinds__
  return kinds and pack(kinds())
end

local function recordMemberText(v, kind)
  if v == nil then
    return ""
  elseif kind == true then
    return System.Char.ToString(v)
  elseif kind then
    return System.EnumToString(v, kind)
  end
  return toString(v)
end

local function recordPrintMembers(this, builder)
  local p = pack(this.__members__())
  local names = recordMemberNames(this, p)
  local kinds = recordMemberKinds(this)
  local n = p.n
  for i = 2, n do
    local k = p[i]
    local v = recordMember(this, k)
    builder:Append(names[i])
    builder:Append(" = ")
    if v ~= nil then
    builder:Append(recordMemberText(v, kinds and kinds[i]))
    end
    if i ~= n then
    builder:Append(", ")
    end
  end
  return true
end

local function recordToString(this)
  local p = pack(this.__members__())
  local names = recordMemberNames(this, p)
  local kinds = recordMemberKinds(this)
  local n = p.n
  local t = { p[1], "{" }
  local count = 3
  for i = 2, n do
    local k = p[i]
    local v = recordMember(this, k)
    t[count] = names[i]
    t[count + 1] = "="
    -- A null value is no text, so a last one leaves two spaces before the "}", as in .NET ("B =  }").
    t[count + 2] = recordMemberText(v, kinds and kinds[i]) .. (i ~= n and "," or "")
    count = count + 3
  end
  t[count] = "}"
  return tconcat(t, ' ')
end

local function recordDeconstruct(this)
  local t = pack(this.__members__())
  for i = 2, t.n do
    t[i] = this[t[i]]
  end
  return unpack(t, 2)
end

defCls("System.RecordType", {
  __eq = recordEquals,
  __clone__ = ValueType.__clone__,
  op_Equality = recordEquals,
  op_Inequality = recordNotEquals,
  GetHashCode = ValueType.GetHashCode,
  Equals = recordEquals,
  EqualsObj = recordEquals,
  PrintMembers = recordPrintMembers,
  ToString = recordToString,
  Deconstruct = recordDeconstruct
})

defStc("System.RecordValueType", {
  __eq = recordEquals,
  op_Equality = recordEquals,
  op_Inequality = recordNotEquals,
  Equals = recordEquals,
  EqualsObj = recordEquals,
  PrintMembers = recordPrintMembers,
  ToString = recordToString,
  Deconstruct = recordDeconstruct
})

local Attribute = defCls("System.Attribute")
defCls("System.FlagsAttribute", { base = { Attribute } })

local Nullable = {
  default = nilFn,
  Value = function (this)
    if this == nil then
      throw(System.InvalidOperationException("Nullable object must have a value."))
    end
    return this
  end,
  EqualsObj = equalsObj,
  GetHashCode = function (this)
    if this == nil then
      return 0
    end
    if type(this) == "table" then
      return this:GetHashCode()
    end
    return hash(this)
  end,
  -- A value of a type parameter that may be a struct comes here too, with its type argument T: an object (a record has
  -- __clone__) is not copied, nor a struct held as an interface or object, which is a box.
  clone = function (t, T)
    if type(t) == "table" and t.class == "S" and (T == nil or T.class == "S") then
      return t:__clone__()
    end
    return t
  end
}

defStc("System.Nullable", function (T)
  return {
    __genericT__ = T
  }
end, Nullable, 1)

function System.isNullable(T)
  return getmetatable(T) == Nullable
end

-- An index is a number: n from the start, -n from the end. The compiler writes every index from the start as an integer,
-- so the float zero is ^0, the end; this needs no sign of zero, which the game's floats may not keep through 1 / x.
local function isFromEnd(index)
  return index < 0 or (index == 0 and math.type(index) == "float")
end

local function indexOffset(index, length)
  if isFromEnd(index) then
    return length + math.tointeger(index)
  end
  return index
end

local function indexToString(index)
  if isFromEnd(index) then
    return "^" .. math.tointeger(-index)
  end
  return tostring(index)
end

local Index = defStc("System.Index", {
  End = -0.0,
  Start = 0,
  IsFromEnd = isFromEnd,
  GetOffset = indexOffset,
  getValue = function (this)
    return isFromEnd(this) and math.tointeger(-this) or this
  end,
  ToString = indexToString
})
setmetatable(Index, {
  __call = function (_, value, fromEnd)
    if value < 0 then
      throw(System.ArgumentOutOfRangeException("Non-negative number required."))
    end
    if fromEnd then
      if value == 0 then
        return -0.0
      end
      return -value
    end
    return value
  end
})

-- A range is { start, end } of two indexes; the compiler writes nil for an end left out.
local Range

local function rangeOffsets(range, length)
  local start, finish = indexOffset(range[1], length), indexOffset(range[2], length)
  if start < 0 or finish > length or start > finish then
    throw(System.ArgumentOutOfRangeException("length"))
  end
  return start, finish - start
end

local function sameIndex(a, b)
  return a == b and isFromEnd(a) == isFromEnd(b)
end

local function newRange(start, finish)
  return setmetatable({ start or 0, finish or -0.0 }, Range)
end

Range = defStc("System.Range", {
  getStart = function (this)
    return this[1]
  end,
  getEnd = function (this)
    return this[2]
  end,
  getAll = function ()
    return newRange(0, -0.0)
  end,
  StartAt = function (start)
    return newRange(start, -0.0)
  end,
  EndAt = function (finish)
    return newRange(0, finish)
  end,
  GetOffsetAndLength = function (this, length)
    return System.ValueTuple(System.Int32, System.Int32)(rangeOffsets(this, length))
  end,
  Equals = function (this, other)
    return sameIndex(this[1], other[1]) and sameIndex(this[2], other[2])
  end,
  EqualsObj = function (this, other)
    return getmetatable(other) == Range and sameIndex(this[1], other[1]) and sameIndex(this[2], other[2])
  end,
  GetHashCode = function (this)
    return indexOffset(this[1], 0) * 31 + indexOffset(this[2], 0)
  end,
  ToString = function (this)
    return indexToString(this[1]) .. ".." .. indexToString(this[2])
  end,
  default = function ()
    return newRange(0, 0)
  end,
  -- source[range]: a string's text, a new array of an array's elements, or the source's own Slice (a List's).
  slice = function (source, range)
    if type(source) == "string" then
      local offset, count = rangeOffsets(range, #source)
      return ssub(source, offset + 1, offset + count)
    end
    local offset, count = rangeOffsets(range, #source)
    local slice = source.Slice
    if slice ~= nil then
      return slice(source, offset, count)
    end
    local t = {}
    table.move(source, offset + 1, offset + count, 1, t)
    return System.arrayFromTable(t, source.__genericT__)
  end
})
setmetatable(Range, {
  __call = function (_, start, finish)
    return newRange(start, finish)
  end
})

local function pointerAddress(p)
  local address = p[3]
  if address == nil then
    address = addr(p)
    p[3] = address
  end
  return address + p[2]
end

local Pointer
local function newPointer(t, i)
  return setmetatable({ t, i }, Pointer)
end

Pointer = {
  __index = false,
  get = function(this)
    local t, i = this[1], this[2]
    return t[i]
  end,
  set = function(this, value)
    local t, i = this[1], this[2]
    t[i] = value
  end,
  __add = function(this, count)
    return newPointer(this[1], this[2] + count)
  end,
  __sub = function(this, count)
    return newPointer(this[1], this[2] - count)
  end,
  __lt = function(t1, t2)
    return pointerAddress(t1) < pointerAddress(t2)
  end,
  __le = function(t1, t2)
    return pointerAddress(t1) <= pointerAddress(t2)
  end
}
Pointer.__index = Pointer

function System.stackalloc(t)
  return newPointer(t, 1)
end

local modules, imports = {}, {}
function System.import(f)
  imports[#imports + 1] = f
end

local namespace
local function defIn(kind, name, f, shown)
  local namespaceName, isClass, shownPath = namespace[1], namespace[2], namespace[3]
  -- The path as the code names the types: a type the compiler renamed (class __index is __index_) has its own name.
  local shownName = shown or name
  if #namespaceName > 0 then
    name = namespaceName .. (isClass and "+" or ".") .. name
    shownName = (shownPath or namespaceName) .. (isClass and "+" or ".") .. shownName
  end
  assert(modules[name] == nil, name)
  namespace[1], namespace[2], namespace[3] = name, kind == "C" or kind == "S", shownName
  local t = f(assembly, global)
  if shownName ~= name then
    t.__shown__ = shownName
  end
  namespace[1], namespace[2], namespace[3] = namespaceName, isClass, shownPath
  modules[isClass and name:gsub("+", ".") or name] = function()
    return def(name, kind, t)
  end
end

namespace = {
  "",
  false,
  __index = false,
  class = function(name, f, shown) defIn("C", name, f, shown) end,
  struct = function(name, f, shown) defIn("S", name, f, shown) end,
  interface = function(name, f, shown) defIn("I", name, f, shown) end,
  enum = function(name, f) defIn("E", name, f) end,
  namespace = function(name, f)
    local namespaceName = namespace[1]
    name = namespaceName .. "." .. name
    namespace[1] = name
    f(namespace)
    namespace[1] = namespaceName
  end
}
namespace.__index = namespace

function System.namespace(name, f)
  if not assembly then assembly = setmetatable({}, namespace) end
  namespace[1] = name
  f(namespace)
  namespace[1], namespace[2] = "", false
end

function System.init(t)
  local path, files = t.path, t.files
  if files then
    path = (path and #path > 0) and (path .. '.') or ""
    for i = 1, #files do
      require(path .. files[i])
    end
  end

  metadatas = {}
  local types = t.types
  if types then
    local classes = {}
    for i = 1, #types do
      local name = types[i]
      local cls = assert(modules[name], name)()
      classes[i] = cls
    end
    assembly.classes = classes
  end

  for i = 1, #imports do
    imports[i](global)
  end

  local b, e = 1, #metadatas
  while true do
    for i = b, e do
      metadatas[i](global)
    end
    local len = #metadatas
    if len == e then
      break
    end
    b, e = e + 1, len
  end

  local main = t.Main
  if main then
    assembly.entryPoint = main
    System.entryAssembly = assembly
  end

  local attributes = t.assembly
  if attributes then
    if type(attributes) == "function" then
      attributes = attributes(global)
    end
    for k, v in pairs(attributes) do
      assembly[k] = v
    end
  end

  local current = assembly
  modules, imports, assembly, metadatas = {}, {}, nil, nil
  return current
end

--System.config = rawget(global, "CSharpLuaSystemConfig") or {}
--local isSingleFile = rawget(global, "CSharpLuaSingleFile")
--if not isSingleFile then
--  return function (config)
--    if config then
--      System.config = config 
--    end
--  end
--end

System.config = {}
