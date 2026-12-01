local System = System
local emptyFn = System.emptyFn
local define = System.define

define("System.Globalization.NumberFormatInfo", {
  getInvariantInfo = emptyFn,
  getCurrentInfo = emptyFn,
})

-- The core has no cultures: each is nil, which the methods that take a provider pass over.
define("System.Globalization.CultureInfo", {
  getInvariantCulture = emptyFn,
  getCurrentCulture = emptyFn,
})

define("System.Globalization.DateTimeFormatInfo", {
  getInvariantInfo = emptyFn,
})