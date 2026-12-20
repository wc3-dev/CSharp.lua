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

local System = _G.System
local define = System.define
local throw = System.throw
local null = System.null
local falseFn = System.falseFn
local each = System.each
local versions = System.versions
local Array = System.Array
local toString = System.toString
local hasHash = System.hasHash

local checkIndexAndCount = System.checkIndexAndCount
local throwFailedVersion = System.throwFailedVersion
local ArgumentNullException = System.ArgumentNullException
local ArgumentException = System.ArgumentException
local KeyNotFoundException = System.KeyNotFoundException
local EqualityComparer = System.EqualityComparer

local pairs = pairs
local next = next
local select = select
local getmetatable = getmetatable
local setmetatable = setmetatable
local tconcat = table.concat
local type = type

local counts = setmetatable({}, { __mode = "k" })
System.counts = counts

local function getCount(this)
  local t = counts[this]
  if t then
    return t[1]
  end
  return 0
end

local function pairsFn(t, i)
  local count =  counts[t]
  if count then
    if count[2] ~= count[3] then
      throwFailedVersion()
    end
  end
  local k, v = next(t, i)
  if v == null then
    return k
  end
  return k, v
end

function System.pairs(t)
  local count = counts[t]
  if count then
    count[3] = count[2]
  end
  return pairsFn, t
end

local KeyValuePairFn
local KeyValuePair = {
  __ctor__ = function (this, ...)
    if select("#", ...) == 0 then
      this[1], this[2] = this.__genericTKey__:default(), this.__genericTValue__:default()
    else
      this[1], this[2] = ...
    end
  end,
  Create = function (key, value, TKey, TValue)
    return setmetatable({ key, value }, KeyValuePairFn(TKey, TValue))
  end,
  Deconstruct = function (this)
    return this[1], this[2]
  end,
  ToString = function (this)
    local t = { "[" }
    local count = 2
    local k, v = this[1], this[2]
    if k ~= nil then
      t[count] = toString(k)
      count = count + 1
    end
    t[count] = ", "
    count = count + 1
    if v ~= nil then
      t[count] = toString(v)
      count = count + 1
    end
    t[count] = "]"
    return tconcat(t)
  end
}

KeyValuePairFn = System.defStc("System.Collections.Generic.KeyValuePair", function(TKey, TValue)
  local cls = {
    __genericTKey__ = TKey,
    __genericTValue__ = TValue,
  }
  return cls
end, KeyValuePair, 2)
System.KeyValuePair = KeyValuePairFn

local function isKeyValuePair(t)
  return getmetatable(getmetatable(t)) == KeyValuePair
end

local DictionaryEnumerator = define("System.Collections.Generic.DictionaryEnumerator", {
  getCurrent = System.getCurrent,
  Dispose = System.emptyFn,
  MoveNext = function (this)
    local t, kind = this.dict, this.kind
    local count = counts[t]
    if this.version ~= (count and count[2] or 0) then
      throwFailedVersion()
    end
    local k, v = next(t, this.index)
    if k ~= nil then
      if kind then
        if v == null then v = nil end
        this.current = setmetatable({ k, v }, t.__genericT__)
      elseif kind == false then
        if v == null then v = nil end
        this.current = v
      else
        this.current = k
      end
      this.index = k
      return true
    else
      if kind then
        this.current = kind
      elseif kind == false then
        this.current = t.__genericTValue__:default()
      else
        this.current = t.__genericTKey__:default()
      end
      return false
    end
  end
})

local function dictionaryEnumerator(t, kind)
  local current
  if not kind then
    local TKey, TValue = t.__genericTKey__, t.__genericTValue__
    kind = setmetatable({ TKey:default(), TValue:default() }, t.__genericT__)
    current = kind
  elseif kind == 1 then
    local TKey = t.__genericTKey__
    current = TKey:default()
    kind = nil
  else
    local TValue = t.__genericTValue__
    current = TValue:default()
    kind = false
  end
  local count = counts[t]
  local en = {
    dict = t,
    version = count and count[2] or 0,
    kind = kind,
    current = current
  }
  return setmetatable(en, DictionaryEnumerator)
end

local DictionaryCollection = define("System.Collections.Generic.DictionaryCollection", function (T)
    return {
      base = { System.ICollection_1(T), System.IReadOnlyCollection_1(T), System.ICollection },
      __genericT__ = T
    }
  end, {
  __ctor__ = function (this, dict, kind)
    this.dict = dict
    this.kind = kind
  end,
  getCount = function (this)
    return getCount(this.dict)
  end,
  Contains = function (this, v)
    if this.kind == 2 then
      return this.dict:ContainsValue(v)
    end
    return this.dict:ContainsKey(v)
  end,
  GetEnumerator = function (this)
    return dictionaryEnumerator(this.dict, this.kind)
  end
}, 1)

local ArrayDictionaryFn
local Dictionary = (function ()
  local function add(this, key, value)
    if key == nil then throw(ArgumentNullException("key")) end
    if this[key] ~= nil then throw(ArgumentException("key already exists")) end
    this[key] = value == nil and null or value
    local t = counts[this]
    if t then
      t[1] = t[1] + 1
      t[2] = t[2] + 1
    else
      counts[this] = { 1, 1 }
    end
  end

  local function remove(this, key)
    if key == nil then throw(ArgumentNullException("key")) end
    if this[key] ~= nil then
      this[key] = nil
      local t = counts[this]
      t[1] = t[1] - 1
      t[2] = t[2] + 1
      return true
    end
    return false
  end

  local function buildFromDictionary(this, dictionary)
    if dictionary == nil then throw(ArgumentNullException("dictionary")) end
    local count = 0
    for k, v in pairs(dictionary) do
      this[k] = v
      count = count + 1
    end
    counts[this] = { count, 0 }
  end

  local function buildHasComparer(this, ...)
    local Dictionary = ArrayDictionaryFn(this.__genericTKey__, this.__genericTValue__)
    setmetatable(this, Dictionary)
    Dictionary.__ctor__(this, ...)
 end

  return {
    getIsFixedSize = falseFn,
    getIsReadOnly = falseFn,
    __ctor__ = function (this, ...)
      local n = select("#", ...)
      if n == 1 then
        local comparer = ...
        if type(comparer) == "table" then
          local equals = comparer.EqualsOf
          if equals == nil then
            buildFromDictionary(this, comparer)
          else
            buildHasComparer(this, ...)
          end
        end
      elseif n == 2 then
        local dictionary, comparer = ...
        if comparer ~= nil then
          buildHasComparer(this, ...)
        end
        if type(dictionary) ~= "number" then
          buildFromDictionary(this, dictionary)
        end
      end
    end,
    AddKeyValue = add,
    Add = function (this, ...)
      local k, v
      if select("#", ...) == 1 then
        local pair = ...
        k, v = pair[1], pair[2]
      else
        k, v = ...
      end
      add(this, k ,v)
    end,
    Clear = function (this)
      for k, _ in pairs(this) do
        this[k] = nil
      end
      counts[this] = nil
    end,
    ContainsKey = function (this, key)
      if key == nil then throw(ArgumentNullException("key")) end
      return this[key] ~= nil
    end,
    ContainsValue = function (this, value)
      if value == nil then
        for _, v in pairs(this) do
          if v == null then
            return true
          end
        end
      else
        local comparer = EqualityComparer(this.__genericTValue__).getDefault()
        local equals = comparer.EqualsOf
          for _, v in pairs(this) do
            if v ~= null then
              if equals(comparer, value, v ) then
                return true
              end
            end
        end
      end
      return false
    end,
    Contains = function (this, pair)
      local key = pair[1]
      if key == nil then throw(ArgumentNullException("key")) end
      local value = this[key]
      if value ~= nil then
        if value == null then value = nil end
        local comparer = EqualityComparer(this.__genericTValue__).getDefault()
        if comparer:EqualsOf(value, pair[2]) then
          return true
        end
      end
      return false
    end,
    CopyTo = function (this, array, index)
      local count = getCount(this)
      checkIndexAndCount(array, index, count)
      if count > 0 then
        local T = this.__genericT__
        index = index + 1
        for k, v in pairs(this) do
          if v == null then v = nil end
          array[index] = setmetatable({ k, v }, T)
          index = index + 1
        end
      end
    end,
    RemoveKey = remove,
    Remove = function (this, key, ...)
      -- Remove(key, out value): the out argument is given as nil.
      if select("#", ...) > 0 then
        local found, value = this:TryGetValue(key)
        if found then
          remove(this, key)
        end
        return found, value
      end
      if isKeyValuePair(key) then
        local k, v = key[1], key[2]
        if k == nil then throw(ArgumentNullException("key")) end
        local value = this[k]
        if value ~= nil then
          if value == null then value = nil end
          local comparer = EqualityComparer(this.__genericTValue__).getDefault()
          if comparer:EqualsOf(value, v) then
            remove(this, k)
            return true
          end
        end
        return false
      end
      return remove(this, key)
    end,
    removeWhere = function (this, match)
      local count = 0
      for k, v in pairs(this) do
       if match(k, v) then
          this[k] = nil
          count = count + 1
       end
      end
      if count > 0 then
        local t = counts[this]
        t[1] = t[1] - count
        t[2] = t[2] + 1
      end
      return count
    end,
    TryAdd = function (this, key, value)
      if key == nil then throw(ArgumentNullException("key")) end
      if this:ContainsKey(key) then
        return false
      end
      this:set(key, value)
      return true
    end,
    TryGetValue = function (this, key)
      if key == nil then throw(ArgumentNullException("key")) end
      local value = this[key]
      if value == nil then
        return false, this.__genericTValue__:default()
      end
      if value == null then return true end
      return true, value
    end,
    getComparer = function (this)
      return EqualityComparer(this.__genericTKey__).getDefault()
    end,
    getCount = getCount,
    get = function (this, key)
      if key == nil then throw(ArgumentNullException("key")) end
      local value = this[key]
      if value == nil then throw(KeyNotFoundException()) end
      if value ~= null then
        return value
      end
      return nil
    end,
    set = function (this, key, value)
      if key == nil then throw(ArgumentNullException("key")) end
      local t = counts[this]
      if t then
        if this[key] == nil then
          t[1] = t[1] + 1
        end
        t[2] = t[2] + 1
      else
        counts[this] = { 1, 1 }
      end
      this[key] = value == nil and null or value
    end,
    GetEnumerator = dictionaryEnumerator,
    getKeys = function (this)
      return DictionaryCollection(this.__genericTKey__)(this, 1)
    end,
    getValues = function (this)
      return DictionaryCollection(this.__genericTValue__)(this, 2)
    end
  }
end)()

local ArrayDictionaryEnumerator = define("System.Collections.Generic.ArrayDictionaryEnumerator", function (T)
  return {
    __genericT__ = T,
    base = { System.IEnumerator_1(T) }
  }
end, {
  getCurrent = System.getCurrent,
  Dispose = System.emptyFn,
  MoveNext = function (this)
    local t = this.list
    if this.version ~= versions[t] then
      throwFailedVersion()
    end
    local index = this.index
    while true do
      local pair = t[index]
      if pair == nil then
        break
      else
        local k = pair[1]
        if k ~= nil then
          local kind = this.kind
          if kind == 0 then
            this.current = pair
          elseif kind then
            this.current = pair[2]
          else
            this.current = k
          end
          this.index = index + 1
          return true
        else
          index = index + 1
        end
      end
    end
    this.current = this.__genericT__:default()
    return false
  end
}, 1)

local arrayDictionaryEnumerator = function (t, kind, T)
  return setmetatable({
    list = t, kind = kind, index = 1, version = versions[t], currnet = T:default()
  }, ArrayDictionaryEnumerator(T))
end

-- The pairs, without the places a Remove left empty.
local arrayDictionaryPairs = function (t)
  return arrayDictionaryEnumerator(t, 0, t.__genericT__)
end

local ArrayDictionaryCollection = define("System.Collections.Generic.ArrayDictionaryCollection", function (T)
  return {
    base = { System.ICollection_1(T), System.IReadOnlyCollection_1(T), System.ICollection },
    __genericT__ = T
  }
  end, {
  __ctor__ = function (this, dict, kind)
    this.dict = dict
    this.kind = kind
  end,
  getCount = function (this)
    return this.dict.count
  end,
  get = function (this, index)
    local p = this.dict[index + 1]
    if p == nil then throw(System.ArgumentOutOfRangeException()) end
    if this.kind then
      return p[2]
    end
    return p[1]
  end,
  Contains = function (this, v)
    if this.kind then
      return this.dict:ContainsValue(v)
    end
    return this.dict:ContainsKey(v)
  end,
  GetEnumerator = function (this)
    return arrayDictionaryEnumerator(this.dict, this.kind, this.__genericT__)
  end
}, 1)

local ArrayDictionary = (function ()
  -- A HashSet keeps null as System.null: its hash code is 0 and the comparer is given nil, as .NET's HashSet gives it.
  local function hashOf(comparer, key)
    if key == null then
      return 0
    end
    return comparer:GetHashCodeOf(key)
  end

  local function equalsOf(comparer, x, y)
    if x == null then x = nil end
    if y == null then y = nil end
    return comparer:EqualsOf(x, y)
  end

  -- indexs is hash code to the first place of the keys with that code, and chain is place to the next place of the same code, so a
  -- Remove only unlinks its place from its own chain and no other key is lost or made unfindable; a code with no key left is not kept.
  local function update(this, add, key, value, set)
    if key == nil then throw(ArgumentNullException("key")) end
    local comparer, indexs, chain = this.comparer, this.indexs, this.chain
    local code = hashOf(comparer, key)
    local head = indexs[code]
    local previous, index = nil, head
    while index ~= nil do
      local pair = this[index]
      if equalsOf(comparer, pair[1], key) then
        if add then
          if set then
            pair[2] = value
            return
          end
          throw(ArgumentException("key already exists"))
        end
        local after = chain[index]
        if previous == nil then
          indexs[code] = after
        else
          chain[previous] = after
        end
        chain[index] = nil
        local freeList, count = this.freeList, this.count
        pair[1], pair[2], pair[3] = nil, nil, freeList
        this.freeList = index
        this.count = count - 1
        versions[this] = (versions[this] or 0) + 1
        return true
      end
      previous, index = index, chain[index]
    end
    if not add then
      return false
    end
    local freeList, count = this.freeList, this.count
    if freeList then
      index = freeList
      local pair = this[index]
      this.freeList = pair[3]
      pair[1], pair[2], pair[3] = key, value, nil
    else
      index = count + 1
      this[index] = setmetatable({ key, value }, this.__genericT__)
    end
    chain[index] = head
    indexs[code] = index
    this.count = count + 1
    versions[this] = (versions[this] or 0) + 1
  end

  local function addRange(this, dictionary)
    if dictionary == nil then throw(ArgumentNullException("dictionary")) end
    for _, pair in each(dictionary) do
      local k, v = pair[1], pair[2]
      if type(k) == "table" and k.class == 'S' then
        k = k:__clone__()
      end
      update(this, true, k, v)
    end
  end

  local function find(this, key)
    local comparer, chain = this.comparer, this.chain
    local index = this.indexs[hashOf(comparer, key)]
    while index ~= nil do
      local pair = this[index]
      if equalsOf(comparer, pair[1], key) then
        return pair
      end
      index = chain[index]
    end
    return nil
  end

  return {
    count = 0,
    getIsFixedSize = falseFn,
    getIsReadOnly = falseFn,
    __ctor__ = function (this, ...)
      local Comparer, dict
      local n = select("#", ...)
      if n == 1 then
        local comparer = ...
        if type(comparer) == "table" then
          local equals = comparer.EqualsOf
          if equals == nil then
            dict = comparer
          else
            Comparer = comparer
          end
        end
      elseif n == 2 then
        local dictionary, comparer = ...
        if type(dictionary) ~= "number" then
          dict = dictionary
        end
        Comparer = comparer
      end
      this.comparer = Comparer or EqualityComparer(this.__genericTKey__).getDefault()
      this.indexs = {}
      this.chain = {}
      if dict then
        addRange(this, dict)
      end
    end,
    AddKeyValue = function (this, k, v)
      update(this, true, k, v)
    end,
    Add = function (this, ...)
      local k, v
      if select("#", ...) == 1 then
        local pair = ...
        k, v = pair[1], pair[2]
      else
        k, v = ...
      end
      update(this, true, k ,v)
    end,
    Clear = function (this)
      -- Removes leave their places behind, which a Clear forgets even when no entry is left.
      if this.count > 0 or this.freeList ~= nil then
        this.indexs, this.chain, this.count, this.freeList = {}, {}, 0, nil
        Array.clear(this)
      end
    end,
    ContainsKey = function (this, key)
      if key == nil then throw(ArgumentNullException("key")) end
      local pair = find(this, key)
      return pair ~= nil
    end,
    ContainsValue = function (this, value)
      local comparer = EqualityComparer(this.__genericTValue__).getDefault()
      local equals = comparer.EqualsOf
      for i = 1, #this do
        local pair = this[i]
        if pair[1] ~= nil and equals(comparer, value, pair[2]) then
          return true
        end
      end
      return false
    end,
    Contains = function (this, pair)
      local key = pair[1]
      if key == nil then throw(ArgumentNullException("key")) end
      local p = find(this, key)
      if p then
        local comparer = EqualityComparer(this.__genericTValue__).getDefault()
        if comparer:EqualsOf(p[2], pair[2]) then
          return true
        end
      end
      return false
    end,
    CopyTo = function (this, array, index)
      local count = this.count
      checkIndexAndCount(array, index, count)
      if count > 0 then
        local T = this.__genericT__
        index = index + 1
        for i = 1, #this do
          local p = this[i]
          local k, v = p[1], p[2]
          if k ~= nil then
            if type(k) == "table" and k.class == 'S' then
              k = k:__clone__()
            end
            array[index] = setmetatable({ k, v }, T)
            index = index + 1
          end
        end
      end
    end,
    RemoveKey = function (this, key)
      return update(this, false, key)
    end,
    Remove = function (this, key, ...)
      -- Remove(key, out value): the out argument is given as nil.
      if select("#", ...) > 0 then
        local found, value = this:TryGetValue(key)
        if found then
          update(this, false, key)
        end
        return found, value
      end
      if isKeyValuePair(key) then
        if this:Contains(key) then
          update(this, false, key[1])
          return true
        end
        return false
      end
      return update(this, false, key)
    end,
    removeWhere = function (this, match)
      local count = 0
      for i = 1, #this do
        local p = this[i]
        local k, v = p[1], p[2]
        if k ~= nil then
          if match(k, v) then
            update(this, false, k)
            count = count + 1
          end
        end
      end
      return count
    end,
    TryAdd = function (this, key, value)
      if key == nil then throw(ArgumentNullException("key")) end
      if this:ContainsKey(key) then
        return false
      end
      this:set(key, value)
      return true
    end,
    TryGetValue = function (this, key)
      if key == nil then throw(ArgumentNullException("key")) end
      local pair = find(this, key)
      if pair then
        return true, pair[2]
      end
      return false, this.__genericTValue__:default()
    end,
    getComparer = function (this)
      return this.comparer
    end,
    getCount = function (this)
      return this.count
    end,
    get = function (this, key)
      if key == nil then throw(ArgumentNullException("key")) end
      local pair = find(this, key)
      if pair then
        return pair[2]
      end
      throw(KeyNotFoundException())
    end,
    set = function (this, key, value)
      update(this, true, key, value, true)
    end,
    GetEnumerator = arrayDictionaryPairs,
    getKeys = function (this)
      return ArrayDictionaryCollection(this.__genericTKey__)(this)
    end,
    getValues = function (this)
      return ArrayDictionaryCollection(this.__genericTValue__)(this, true)
    end
  }
end)()

ArrayDictionaryFn = define("System.Collections.Generic.ArrayDictionary", function(TKey, TValue)
  return {
    base = { System.IDictionary_2(TKey, TValue), System.IDictionary, System.IReadOnlyDictionary_2(TKey, TValue) },
    __genericT__ = KeyValuePairFn(TKey, TValue),
    __genericTKey__ = TKey,
    __genericTValue__ = TValue,
  }
end, ArrayDictionary, 2)

function System.dictionaryFromTable(t, TKey, TValue)
  return setmetatable(t, Dictionary(TKey, TValue))
end

function System.isDictLike(t)
  return type(t) == "table" and t.GetEnumerator == dictionaryEnumerator
end

local DictionaryFn = define("System.Collections.Generic.Dictionary", function(TKey, TValue)
  local array
  if hasHash(TKey) then
    array = ArrayDictionary
  end
  return {
    base = { System.IDictionary_2(TKey, TValue), System.IDictionary, System.IReadOnlyDictionary_2(TKey, TValue) },
    __genericT__ = KeyValuePairFn(TKey, TValue),
    __genericTKey__ = TKey,
    __genericTValue__ = TValue,
  }, array
end, Dictionary, 2)

System.Dictionary = DictionaryFn
System.ArrayDictionary = ArrayDictionaryFn

local Object = System.Object
System.Hashtable = DictionaryFn(Object, Object)

System.CollectionExtensions = define("System.Collections.Generic.CollectionExtensions", {
  -- (dictionary, key, TKey, TValue), or (dictionary, key, defaultValue, TKey, TValue).
  GetValueOrDefault = function (dictionary, key, ...)
    if dictionary == nil then throw(ArgumentNullException("dictionary")) end
    local found, value = dictionary:TryGetValue(key)
    if found then
      return value
    end
    if select("#", ...) == 3 then
      return (...)
    end
    local _, TValue = ...
    return TValue:default()
  end
})
