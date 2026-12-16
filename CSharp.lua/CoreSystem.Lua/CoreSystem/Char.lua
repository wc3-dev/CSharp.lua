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
local Int = System.Int
local ArgumentNullException = System.ArgumentNullException
local ArgumentOutOfRangeException = System.ArgumentOutOfRangeException

local setmetatable = setmetatable
local byte = string.byte

local isSeparatorTable = {
  [0x2028] = true,
  [0x2029] = true,
  [0x0020] = true,
  [0x00A0] = true,
  [0x1680] = true,
  [0x202F] = true,
  [0x205F] = true,
  [0x3000] = true,
}

local isSymbolTable = {
  [36] = true,
  [43] = true,
  [60] = true,
  [61] = true,
  [62] = true,
  [94] = true,
  [96] = true,
  [124] = true,
  [126] = true,
}

--https://msdn.microsoft.com/zh-cn/library/t809ektx(v=vs.110).aspx
local isWhiteSpace = {
  [0x0020] = true,
  [0x00A0] = true,
  [0x1680] = true,
  [0x202F] = true,
  [0x205F] = true,
  [0x3000] = true,
  [0x2028] = true,
  [0x2029] = true,
  [0x0085] = true,
}

-- Classes of the chars from 128 up, as .NET (the Unicode data of its char.IsLetter, IsUpper, IsLower, IsDigit, IsNumber,
-- IsPunctuation, IsSymbol, GetNumericValue and ToUpperInvariant, ToLowerInvariant), kept as text and made into arrays when
-- one is first asked. Each item is a char ("e9"), a run of chars ("c0-d6") or a run of every other char ("100~12f": 100,
-- 102, ...), in hex; a case map item ends in "=" and the distance to the char it maps to; a numeric item ends in "=" and the
-- number of its first char (the next chars count up from it) or a fraction ("bd=1/2"). A char of 128 to 255 is one byte in
-- a string, read as the char of that number. IsSeparator and IsWhiteSpace are short enough as lists.
local letterRanges = {
  "aa,b5,ba,c0-d6,d8-f6,f8-2c1,2c6-2d1,2e0-2e4,2ec~2ee,370-374,376-377,37a-37d,37f,386~388,389-38a,38c~38e,," ..
  "38f-3a1,3a3-3f5,3f7-481,48a-52f,531-556,559,560-588,5d0-5ea,5ef-5f2,620-64a,66e-66f,671-6d3,6d5,6e5-6e6,," ..
  "6ee-6ef,6fa-6fc,6ff,710~712,713-72f,74d-7a5,7b1,7ca-7ea,7f4-7f5,7fa,800-815,81a,824,828,840-858,860-86a,," ..
  "870-887,889-88e,8a0-8c9,904-939,93d,950,958-961,971-980,985-98c,98f-990,993-9a8,9aa-9b0,9b2,9b6-9b9,9bd,9ce,," ..
  "9dc-9dd,9df-9e1,9f0-9f1,9fc,a05-a0a,a0f-a10,a13-a28,a2a-a30,a32-a33,a35-a36,a38-a39,a59-a5c,a5e,a72-a74,," ..
  "a85-a8d,a8f-a91,a93-aa8,aaa-ab0,ab2-ab3,ab5-ab9,abd,ad0,ae0-ae1,af9,b05-b0c,b0f-b10,b13-b28,b2a-b30,b32-b33,," ..
  "b35-b39,b3d,b5c-b5d,b5f-b61,b71,b83~b85,b86-b8a,b8e-b90,b92-b95,b99-b9a,b9c~b9e,b9f,ba3-ba4,ba8-baa,bae-bb9,," ..
  "bd0,c05-c0c,c0e-c10,c12-c28,c2a-c39,c3d,c58-c5a,c5d,c60-c61,c80,c85-c8c,c8e-c90,c92-ca8,caa-cb3,cb5-cb9,cbd,," ..
  "cdd-cde,ce0-ce1,cf1-cf2,d04-d0c,d0e-d10,d12-d3a,d3d,d4e,d54-d56,d5f-d61,d7a-d7f,d85-d96,d9a-db1,db3-dbb,dbd,," ..
  "dc0-dc6,e01-e30,e32-e33,e40-e46,e81-e82,e84~e86,e87-e8a,e8c-ea3,ea5~ea7,ea8-eb0,eb2-eb3,ebd,ec0-ec4,ec6,," ..
  "edc-edf,f00,f40-f47,f49-f6c,f88-f8c,1000-102a,103f,1050-1055,105a-105d,1061,1065-1066,106e-1070,1075-1081,," ..
  "108e,10a0-10c5,10c7,10cd,10d0-10fa,10fc-1248,124a-124d,1250-1256,1258~125a,125b-125d,1260-1288,128a-128d,," ..
  "1290-12b0,12b2-12b5,12b8-12be,12c0~12c2,12c3-12c5,12c8-12d6,12d8-1310,1312-1315,1318-135a,1380-138f,13a0-13f5,," ..
  "13f8-13fd,1401-166c,166f-167f,1681-169a,16a0-16ea,16f1-16f8,1700-1711,171f-1731,1740-1751,1760-176c,176e-1770,," ..
  "1780-17b3,17d7,17dc,1820-1878,1880-1884,1887-18a8,18aa,18b0-18f5,1900-191e,1950-196d,1970-1974,1980-19ab,," ..
  "19b0-19c9,1a00-1a16,1a20-1a54,1aa7,1b05-1b33,1b45-1b4c,1b83-1ba0,1bae-1baf,1bba-1be5,1c00-1c23,1c4d-1c4f,," ..
  "1c5a-1c7d,1c80-1c8a,1c90-1cba,1cbd-1cbf,1ce9-1cec,1cee-1cf3,1cf5-1cf6,1cfa,1d00-1dbf,1e00-1f15,1f18-1f1d,," ..
  "1f20-1f45,1f48-1f4d,1f50-1f57,1f59~1f5f,1f60-1f7d,1f80-1fb4,1fb6-1fbc,1fbe,1fc2-1fc4,1fc6-1fcc,1fd0-1fd3,," ..
  "1fd6-1fdb,1fe0-1fec,1ff2-1ff4,1ff6-1ffc,2071,207f,2090-209c,2102,2107,210a-2113,2115,2119-211d,2124~212a,," ..
  "212b-212d,212f-2139,213c-213f,2145-2149,214e,2183-2184,2c00-2ce4,2ceb-2cee,2cf2-2cf3,2d00-2d25,2d27,2d2d,," ..
  "2d30-2d67,2d6f,2d80-2d96,2da0-2da6,2da8-2dae,2db0-2db6,2db8-2dbe,2dc0-2dc6,2dc8-2dce,2dd0-2dd6,2dd8-2dde,2e2f,," ..
  "3005-3006,3031-3035,303b-303c,3041-3096,309d-309f,30a1-30fa,30fc-30ff,3105-312f,3131-318e,31a0-31bf,31f0-31ff,," ..
  "3400-4dbf,4e00-a48c,a4d0-a4fd,a500-a60c,a610-a61f,a62a-a62b,a640-a66e,a67f-a69d,a6a0-a6e5,a717-a71f,a722-a788,," ..
  "a78b-a7cd,a7d0-a7d1,a7d3~a7d5,a7d6-a7dc,a7f2-a801,a803-a805,a807-a80a,a80c-a822,a840-a873,a882-a8b3,a8f2-a8f7,," ..
  "a8fb~a8fd,a8fe,a90a-a925,a930-a946,a960-a97c,a984-a9b2,a9cf,a9e0-a9e4,a9e6-a9ef,a9fa-a9fe,aa00-aa28,aa40-aa42,," ..
  "aa44-aa4b,aa60-aa76,aa7a,aa7e-aaaf,aab1,aab5-aab6,aab9-aabd,aac0~aac2,aadb-aadd,aae0-aaea,aaf2-aaf4,ab01-ab06,," ..
  "ab09-ab0e,ab11-ab16,ab20-ab26,ab28-ab2e,ab30-ab5a,ab5c-ab69,ab70-abe2,ac00-d7a3,d7b0-d7c6,d7cb-d7fb,f900-fa6d,," ..
  "fa70-fad9,fb00-fb06,fb13-fb17,fb1d~fb1f,fb20-fb28,fb2a-fb36,fb38-fb3c,fb3e~fb40,fb41~fb43,fb44~fb46,fb47-fbb1,," ..
  "fbd3-fd3d,fd50-fd8f,fd92-fdc7,fdf0-fdfb,fe70-fe74,fe76-fefc,ff21-ff3a,ff41-ff5a,ff66-ffbe,ffc2-ffc7,ffca-ffcf,," ..
  "ffd2-ffd7,ffda-ffdc"
}
local upperRanges = {
  "c0-d6,d8-de,100~136,139~147,14a~178,179~17d,181-182,184~186,187~189,18a-18b,18e-191,193-194,196-198,19c-19d,," ..
  "19f-1a0,1a2~1a6,1a7~1a9,1ac~1ae,1af~1b1,1b2-1b3,1b5~1b7,1b8,1bc,1c4,1c7,1ca,1cd~1db,1de~1ee,1f1,1f4~1f6,," ..
  "1f7-1f8,1fa~232,23a-23b,23d-23e,241~243,244-246,248~24e,370~372,376,37f,386~388,389-38a,38c~38e,38f~391,," ..
  "392-3a1,3a3-3ab,3cf,3d2-3d4,3d8~3ee,3f4,3f7~3f9,3fa,3fd-42f,460~480,48a~4c0,4c1~4cd,4d0~52e,531-556,10a0-10c5,," ..
  "10c7,10cd,13a0-13f5,1c89,1c90-1cba,1cbd-1cbf,1e00~1e94,1e9e~1efe,1f08-1f0f,1f18-1f1d,1f28-1f2f,1f38-1f3f,," ..
  "1f48-1f4d,1f59~1f5f,1f68-1f6f,1fb8-1fbb,1fc8-1fcb,1fd8-1fdb,1fe8-1fec,1ff8-1ffb,2102,2107,210b-210d,2110-2112,," ..
  "2115,2119-211d,2124~212a,212b-212d,2130-2133,213e-213f,2145,2183,2c00-2c2f,2c60~2c62,2c63-2c64,2c67~2c6d,," ..
  "2c6e-2c70,2c72,2c75,2c7e-2c80,2c82~2ce2,2ceb~2ced,2cf2,a640~a66c,a680~a69a,a722~a72e,a732~a76e,a779~a77d,," ..
  "a77e~a786,a78b~a78d,a790~a792,a796~a7aa,a7ab-a7ae,a7b0-a7b4,a7b6~a7c4,a7c5-a7c7,a7c9~a7cb,a7cc,a7d0,a7d6~a7dc,," ..
  "a7f5,ff21-ff3a"
}
local lowerRanges = {
  "b5,df-f6,f8-ff,101~137,138~148,149~177,17a~17e,17f-180,183~185,188,18c-18d,192,195,199-19b,19e,1a1~1a5,," ..
  "1a8~1aa,1ab~1ad,1b0,1b4~1b6,1b9-1ba,1bd-1bf,1c6,1c9,1cc~1dc,1dd~1ef,1f0,1f3~1f5,1f9~233,234-239,23c,23f-240,," ..
  "242,247~24f,250-293,295-2af,371~373,377,37b-37d,390,3ac-3ce,3d0-3d1,3d5-3d7,3d9~3ef,3f0-3f3,3f5,3f8,3fb-3fc,," ..
  "430-45f,461~481,48b~4bf,4c2~4ce,4cf~52f,560-588,10d0-10fa,10fd-10ff,13f8-13fd,1c80-1c88,1c8a,1d00-1d2b,," ..
  "1d6b-1d77,1d79-1d9a,1e01~1e95,1e96-1e9d,1e9f~1eff,1f00-1f07,1f10-1f15,1f20-1f27,1f30-1f37,1f40-1f45,1f50-1f57,," ..
  "1f60-1f67,1f70-1f7d,1f80-1f87,1f90-1f97,1fa0-1fa7,1fb0-1fb4,1fb6-1fb7,1fbe,1fc2-1fc4,1fc6-1fc7,1fd0-1fd3,," ..
  "1fd6-1fd7,1fe0-1fe7,1ff2-1ff4,1ff6-1ff7,210a,210e-210f,2113,212f,2134,2139,213c-213d,2146-2149,214e,2184,," ..
  "2c30-2c5f,2c61,2c65-2c66,2c68~2c6c,2c71~2c73,2c74~2c76,2c77-2c7b,2c81~2ce3,2ce4,2cec~2cee,2cf3,2d00-2d25,2d27,," ..
  "2d2d,a641~a66d,a681~a69b,a723~a72f,a730-a731,a733~a771,a772-a778,a77a~a77c,a77f~a787,a78c~a78e,a791~a793,," ..
  "a794-a795,a797~a7a9,a7af,a7b5~a7c3,a7c8~a7ca,a7cd,a7d1~a7db,a7f6,a7fa,ab30-ab5a,ab60-ab68,ab70-abbf,fb00-fb06,," ..
  "fb13-fb17,ff41-ff5a"
}
local toUpperMap = {
  "b5=743,e0-f6=-32,f8-fe=-32,ff=121,101~12f=-1,133~137=-1,13a~148=-1,14b~177=-1,17a~17e=-1,17f=-300,180=195,," ..
  "183~185=-1,188=-1,18c=-1,192=-1,195=97,199=-1,19a=163,19e=130,1a1~1a5=-1,1a8=-1,1ad=-1,1b0=-1,1b4~1b6=-1,," ..
  "1b9=-1,1bd=-1,1bf=56,1c5=-1,1c6=-2,1c8=-1,1c9=-2,1cb=-1,1cc=-2,1ce~1dc=-1,1dd=-79,1df~1ef=-1,1f2=-1,1f3=-2,," ..
  "1f5=-1,1f9~21f=-1,223~233=-1,23c=-1,23f-240=10815,242=-1,247~24f=-1,250=10783,251=10780,252=10782,253=-210,," ..
  "254=-206,256-257=-205,259=-202,25b=-203,25c=42319,260=-205,261=42315,263=-207,265=42280,266=42308,268=-209,," ..
  "269=-211,26a=42308,26b=10743,26c=42305,26f=-211,271=10749,272=-213,275=-214,27d=10727,280=-218,282=42307,," ..
  "283=-218,287=42282,288=-218,289=-69,28a-28b=-217,28c=-71,292=-219,29d=42261,29e=42258,345=84,371~373=-1,," ..
  "377=-1,37b-37d=130,3ac=-38,3ad-3af=-37,3b1-3c1=-32,3c2=-31,3c3-3cb=-32,3cc=-64,3cd-3ce=-63,3d0=-62,3d1=-57,," ..
  "3d5=-47,3d6=-54,3d7=-8,3d9~3ef=-1,3f0=-86,3f1=-80,3f2=7,3f3=-116,3f5=-96,3f8=-1,3fb=-1,430-44f=-32,," ..
  "450-45f=-80,461~481=-1,48b~4bf=-1,4c2~4ce=-1,4cf=-15,4d1~52f=-1,561-586=-48,10d0-10fa=3008,10fd-10ff=3008,," ..
  "13f8-13fd=-8,1c80=-6254,1c81=-6253,1c82=-6244,1c83-1c84=-6242,1c85=-6243,1c86=-6236,1c87=-6181,1c88=35266,," ..
  "1d79=35332,1d7d=3814,1d8e=35384,1e01~1e95=-1,1e9b=-59,1ea1~1eff=-1,1f00-1f07=8,1f10-1f15=8,1f20-1f27=8,," ..
  "1f30-1f37=8,1f40-1f45=8,1f51~1f57=8,1f60-1f67=8,1f70-1f71=74,1f72-1f75=86,1f76-1f77=100,1f78-1f79=128,," ..
  "1f7a-1f7b=112,1f7c-1f7d=126,1f80-1f87=8,1f90-1f97=8,1fa0-1fa7=8,1fb0-1fb1=8,1fb3=9,1fbe=-7205,1fc3=9,," ..
  "1fd0-1fd1=8,1fe0-1fe1=8,1fe5=7,1ff3=9,214e=-28,2170-217f=-16,2184=-1,24d0-24e9=-26,2c30-2c5f=-48,2c61=-1,," ..
  "2c65=-10795,2c66=-10792,2c68~2c6c=-1,2c73=-1,2c76=-1,2c81~2ce3=-1,2cec~2cee=-1,2cf3=-1,2d00-2d25=-7264,," ..
  "2d27=-7264,2d2d=-7264,a641~a66d=-1,a681~a69b=-1,a723~a72f=-1,a733~a76f=-1,a77a~a77c=-1,a77f~a787=-1,a78c=-1,," ..
  "a791~a793=-1,a794=48,a797~a7a9=-1,a7b5~a7c3=-1,a7c8~a7ca=-1,a7d1=-1,a7d7~a7d9=-1,a7f6=-1,ab53=-928,," ..
  "ab70-abbf=-38864,ff41-ff5a=-32"
}
local toLowerMap = {
  "c0-d6=32,d8-de=32,100~12e=1,132~136=1,139~147=1,14a~176=1,178=-121,179~17d=1,181=210,182~184=1,186=206,187=1,," ..
  "189-18a=205,18b=1,18e=79,18f=202,190=203,191=1,193=205,194=207,196=211,197=209,198=1,19c=211,19d=213,19f=214,," ..
  "1a0~1a4=1,1a6=218,1a7=1,1a9=218,1ac=1,1ae=218,1af=1,1b1-1b2=217,1b3~1b5=1,1b7=219,1b8=1,1bc=1,1c4=2,1c5=1,," ..
  "1c7=2,1c8=1,1ca=2,1cb~1db=1,1de~1ee=1,1f1=2,1f2~1f4=1,1f6=-97,1f7=-56,1f8~21e=1,220=-130,222~232=1,23a=10795,," ..
  "23b=1,23d=-163,23e=10792,241=1,243=-195,244=69,245=71,246~24e=1,370~372=1,376=1,37f=116,386=38,388-38a=37,," ..
  "38c=64,38e-38f=63,391-3a1=32,3a3-3ab=32,3cf=8,3d8~3ee=1,3f4=-60,3f7=1,3f9=-7,3fa=1,3fd-3ff=-130,400-40f=80,," ..
  "410-42f=32,460~480=1,48a~4be=1,4c0=15,4c1~4cd=1,4d0~52e=1,531-556=48,10a0-10c5=7264,10c7=7264,10cd=7264,," ..
  "13a0-13ef=38864,13f0-13f5=8,1c90-1cba=-3008,1cbd-1cbf=-3008,1e00~1e94=1,1e9e=-7615,1ea0~1efe=1,1f08-1f0f=-8,," ..
  "1f18-1f1d=-8,1f28-1f2f=-8,1f38-1f3f=-8,1f48-1f4d=-8,1f59~1f5f=-8,1f68-1f6f=-8,1f88-1f8f=-8,1f98-1f9f=-8,," ..
  "1fa8-1faf=-8,1fb8-1fb9=-8,1fba-1fbb=-74,1fbc=-9,1fc8-1fcb=-86,1fcc=-9,1fd8-1fd9=-8,1fda-1fdb=-100,," ..
  "1fe8-1fe9=-8,1fea-1feb=-112,1fec=-7,1ff8-1ff9=-128,1ffa-1ffb=-126,1ffc=-9,2126=-7517,212a=-8383,212b=-8262,," ..
  "2132=28,2160-216f=16,2183=1,24b6-24cf=26,2c00-2c2f=48,2c60=1,2c62=-10743,2c63=-3814,2c64=-10727,2c67~2c6b=1,," ..
  "2c6d=-10780,2c6e=-10749,2c6f=-10783,2c70=-10782,2c72=1,2c75=1,2c7e-2c7f=-10815,2c80~2ce2=1,2ceb~2ced=1,2cf2=1,," ..
  "a640~a66c=1,a680~a69a=1,a722~a72e=1,a732~a76e=1,a779~a77b=1,a77d=-35332,a77e~a786=1,a78b=1,a78d=-42280,," ..
  "a790~a792=1,a796~a7a8=1,a7aa=-42308,a7ab=-42319,a7ac=-42315,a7ad=-42305,a7ae=-42308,a7b0=-42258,a7b1=-42282,," ..
  "a7b2=-42261,a7b3=928,a7b4~a7c2=1,a7c4=-48,a7c5=-42307,a7c6=-35384,a7c7~a7c9=1,a7d0=1,a7d6~a7d8=1,a7f5=1,," ..
  "ff21-ff3a=32"
}

local digitRanges = {
  "660-669,6f0-6f9,7c0-7c9,966-96f,9e6-9ef,a66-a6f,ae6-aef,b66-b6f,be6-bef,c66-c6f,ce6-cef,d66-d6f,de6-def,e50-e59," ..
  "ed0-ed9,f20-f29,1040-1049,1090-1099,17e0-17e9,1810-1819,1946-194f,19d0-19d9,1a80-1a89,1a90-1a99,1b50-1b59," ..
  "1bb0-1bb9,1c40-1c49,1c50-1c59,a620-a629,a8d0-a8d9,a900-a909,a9d0-a9d9,a9f0-a9f9,aa50-aa59,abf0-abf9,ff10-ff19"
}
local numberRanges = {
  "b2-b3,b9,bc-be,660-669,6f0-6f9,7c0-7c9,966-96f,9e6-9ef,9f4-9f9,a66-a6f,ae6-aef,b66-b6f,b72-b77,be6-bf2,c66-c6f," ..
  "c78-c7e,ce6-cef,d58-d5e,d66-d78,de6-def,e50-e59,ed0-ed9,f20-f33,1040-1049,1090-1099,1369-137c,16ee-16f0," ..
  "17e0-17e9,17f0-17f9,1810-1819,1946-194f,19d0-19da,1a80-1a89,1a90-1a99,1b50-1b59,1bb0-1bb9,1c40-1c49,1c50-1c59," ..
  "2070,2074-2079,2080-2089,2150-2182,2185-2189,2460-249b,24ea-24ff,2776-2793,2cfd,3007,3021-3029,3038-303a," ..
  "3192-3195,3220-3229,3248-324f,3251-325f,3280-3289,32b1-32bf,a620-a629,a6e6-a6ef,a830-a835,a8d0-a8d9,a900-a909," ..
  "a9d0-a9d9,a9f0-a9f9,aa50-aa59,abf0-abf9,ff10-ff19"
}
local punctuationRanges = {
  "a1,a7,ab,b6-b7,bb,bf,37e,387,55a-55f,589-58a,5be,5c0,5c3,5c6,5f3-5f4,609-60a,60c-60d,61b,61d-61f,66a-66d,6d4," ..
  "700-70d,7f7-7f9,830-83e,85e,964-965,970,9fd,a76,af0,c77,c84,df4,e4f,e5a-e5b,f04-f12,f14,f3a-f3d,f85,fd0-fd4," ..
  "fd9-fda,104a-104f,10fb,1360-1368,1400,166e,169b-169c,16eb-16ed,1735-1736,17d4-17d6,17d8-17da,1800-180a," ..
  "1944-1945,1a1e-1a1f,1aa0-1aa6,1aa8-1aad,1b4e-1b4f,1b5a-1b60,1b7d-1b7f,1bfc-1bff,1c3b-1c3f,1c7e-1c7f,1cc0-1cc7," ..
  "1cd3,2010-2027,2030-2043,2045-2051,2053-205e,207d-207e,208d-208e,2308-230b,2329-232a,2768-2775,27c5-27c6," ..
  "27e6-27ef,2983-2998,29d8-29db,29fc-29fd,2cf9-2cfc,2cfe-2cff,2d70,2e00-2e2e,2e30-2e4f,2e52-2e5d,3001-3003," ..
  "3008-3011,3014-301f,3030,303d,30a0,30fb,a4fe-a4ff,a60d-a60f,a673,a67e,a6f2-a6f7,a874-a877,a8ce-a8cf,a8f8-a8fa," ..
  "a8fc,a92e-a92f,a95f,a9c1-a9cd,a9de-a9df,aa5c-aa5f,aade-aadf,aaf0-aaf1,abeb,fd3e-fd3f,fe10-fe19,fe30-fe52," ..
  "fe54-fe61,fe63,fe68,fe6a-fe6b,ff01-ff03,ff05-ff0a,ff0c-ff0f,ff1a-ff1b,ff1f-ff20,ff3b-ff3d,ff3f,ff5b~ff5f," ..
  "ff60-ff65"
}
local symbolRanges = {
  "a2-a6,a8-a9,ac,ae-b1,b4,b8,d7,f7,2c2-2c5,2d2-2df,2e5-2eb,2ed,2ef-2ff,375,384-385,3f6,482,58d-58f,606-608,60b," ..
  "60e-60f,6de,6e9,6fd-6fe,7f6,7fe-7ff,888,9f2-9f3,9fa-9fb,af1,b70,bf3-bfa,c7f,d4f,d79,e3f,f01-f03,f13,f15-f17," ..
  "f1a-f1f,f34~f38,fbe-fc5,fc7-fcc,fce-fcf,fd5-fd8,109e-109f,1390-1399,166d,17db,1940,19de-19ff,1b61-1b6a," ..
  "1b74-1b7c,1fbd,1fbf-1fc1,1fcd-1fcf,1fdd-1fdf,1fed-1fef,1ffd-1ffe,2044,2052,207a-207c,208a-208c,20a0-20c0," ..
  "2100-2101,2103-2106,2108-2109,2114,2116-2118,211e-2123,2125~2129,212e,213a-213b,2140-2144,214a-214d,214f," ..
  "218a-218b,2190-2307,230c-2328,232b-2429,2440-244a,249c-24e9,2500-2767,2794-27c4,27c7-27e5,27f0-2982,2999-29d7," ..
  "29dc-29fb,29fe-2b73,2b76-2b95,2b97-2bff,2ce5-2cea,2e50-2e51,2e80-2e99,2e9b-2ef3,2f00-2fd5,2ff0-2fff,3004," ..
  "3012-3013,3020,3036-3037,303e-303f,309b-309c,3190-3191,3196-319f,31c0-31e5,31ef,3200-321e,322a-3247,3250," ..
  "3260-327f,328a-32b0,32c0-33ff,4dc0-4dff,a490-a4c6,a700-a716,a720-a721,a789-a78a,a828-a82b,a836-a839,aa77-aa79," ..
  "ab5b,ab6a-ab6b,fb29,fbb2-fbc2,fd40-fd4f,fdcf,fdfc-fdff,fe62,fe64-fe66,fe69,ff04,ff0b,ff1c-ff1e,ff3e,ff40,ff5c," ..
  "ff5e,ffe0-ffe6,ffe8-ffee,fffc-fffd"
}
local numericRanges = {
  "b2-b3=2,b9=1,bc=1/4,bd=1/2,be=3/4,660-669=0,6f0-6f9=0,7c0-7c9=0,966-96f=0,9e6-9ef=0,9f4=1/16,9f5=1/8,9f6=3/16," ..
  "9f7=1/4,9f8=3/4,9f9=16,a66-a6f=0,ae6-aef=0,b66-b6f=0,b72=1/4,b73=1/2,b74=3/4,b75=1/16,b76=1/8,b77=3/16," ..
  "be6-bf0=0,bf1=100,bf2=1000,c66-c6f=0,c78-c7b=0,c7c-c7e=1,ce6-cef=0,d58=1/160,d59=1/40,d5a=3/80,d5b=1/20," ..
  "d5c=1/10,d5d=3/20,d5e=1/5,d66-d70=0,d71=100,d72=1000,d73=1/4,d74=1/2,d75=3/4,d76=1/16,d77=1/8,d78=3/16," ..
  "de6-def=0,e50-e59=0,ed0-ed9=0,f20-f29=0,f2a=1/2,f2b=3/2,f2c=5/2,f2d=7/2,f2e=9/2,f2f=11/2,f30=13/2,f31=15/2," ..
  "f32=17/2,f33=-1/2,1040-1049=0,1090-1099=0,1369-1372=1,1373=20,1374=30,1375=40,1376=50,1377=60,1378=70,1379=80," ..
  "137a=90,137b=100,137c=10000,16ee-16f0=17,17e0-17e9=0,17f0-17f9=0,1810-1819=0,1946-194f=0,19d0-19d9=0,19da=1," ..
  "1a80-1a89=0,1a90-1a99=0,1b50-1b59=0,1bb0-1bb9=0,1c40-1c49=0,1c50-1c59=0,2070=0,2074-2079=4,2080-2089=0,2150=1/7," ..
  "2151=1/9,2152=1/10,2153=1/3,2154=2/3,2155=1/5,2156=2/5,2157=3/5,2158=4/5,2159=1/6,215a=5/6,215b=1/8,215c=3/8," ..
  "215d=5/8,215e=7/8,215f=1,2160-216b=1,216c=50,216d=100,216e=500,216f=1000,2170-217b=1,217c=50,217d=100,217e=500," ..
  "217f=1000,2180=1000,2181=5000,2182=10000,2185=6,2186=50,2187=50000,2188=100000,2189=0,2460-2473=1,2474-2487=1," ..
  "2488-249b=1,24ea=0,24eb-24f4=11,24f5-24fe=1,24ff=0,2776-277f=1,2780-2789=1,278a-2793=1,2cfd=1/2,3007=0," ..
  "3021-3029=1,3038=10,3039=20,303a=30,3192-3195=1,3220-3229=1,3248=10,3249=20,324a=30,324b=40,324c=50,324d=60," ..
  "324e=70,324f=80,3251-325f=21,3280-3289=1,32b1-32bf=36,a620-a629=0,a6e6-a6ee=1,a6ef=0,a830=1/4,a831=1/2,a832=3/4," ..
  "a833=1/16,a834=1/8,a835=3/16,a8d0-a8d9=0,a900-a909=0,a9d0-a9d9=0,a9f0-a9f9=0,aa50-aa59=0,abf0-abf9=0,f96b=3," ..
  "f973=10,f978=2,f9b2=0,f9d1=6,f9d3=6,f9fd=10,ff10-ff19=0"
}

local function fraction(text)
  local n, d = text:match("^(-?%d+)/(%d+)$")
  return n and tonumber(n) / tonumber(d) or 0
end

local function parseRanges(parts)
  local text = table.concat(parts, ",")
  local los, his, steps, deltas = {}, {}, {}, {}
  local n = 0
  for lo, kind, hi, delta in text:gmatch("(%x+)([-~]?)(%x*)=?(-?[%d/]*)") do
    n = n + 1
    lo = tonumber(lo, 16)
    los[n] = lo
    his[n] = hi ~= "" and tonumber(hi, 16) or lo
    steps[n] = kind == "~" and 2 or 1
    deltas[n] = tonumber(delta) or fraction(delta)
  end
  return { los = los, his = his, steps = steps, deltas = deltas, n = n }
end

-- The index of the run c is in, or nil.
local function findRun(set, c)
  local los, lo, hi = set.los, 1, set.n
  while lo <= hi do
    local mid = (lo + hi) // 2
    if los[mid] <= c then
      lo = mid + 1
    else
      hi = mid - 1
    end
  end
  if hi >= 1 and c <= set.his[hi] and (set.steps[hi] == 1 or (c - los[hi]) % 2 == 0) then
    return hi
  end
end

local ranges = setmetatable({}, { __index = function (t, parts)
  local set = parseRanges(parts)
  t[parts] = set
  return set
end })

local function inRanges(parts, c)
  return findRun(ranges[parts], c) ~= nil
end

-- The number of the char c, which a run of chars has counting up from its first (a fraction is a run of one).
local function numeric(c)
  local set = ranges[numericRanges]
  local i = findRun(set, c)
  return i and set.deltas[i] + (c - set.los[i]) or -1
end

local function mapped(parts, c)
  local set = ranges[parts]
  local i = findRun(set, c)
  return i and c + set.deltas[i] or c
end

local function get(s, index)
  if s == nil then throw(ArgumentNullException("s")) end
  local c = byte(s, index + 1)
  if not c then throw(ArgumentOutOfRangeException("index")) end
  return c
end

local function isAsciiLetter(c)
  return (c >= 65 and c <= 90) or (c >= 97 and c <= 122)
end

local function isDigit(c, index)
  if index then
    c = get(c, index)
  end
  if c < 128 then
    return c >= 48 and c <= 57
  end
  return inRanges(digitRanges, c)
end

-- https://msdn.microsoft.com/zh-cn/library/yyxz6h5w(v=vs.110).aspx
local function isLetter(c, index)
  if index then
    c = get(c, index)
  end
  if c < 128 then
    return isAsciiLetter(c)
  end
  return inRanges(letterRanges, c)
end

local Char = System.defStc("System.Char", {
  ToString = string.char,
  CompareTo = System.Int16.CompareTo,
  CompareToObj = System.Int16.CompareToObj,
  Equals = Int.Equals,
  EqualsObj = Int.EqualsObj,
  GetHashCode = Int.GetHashCode,
  default = Int.default,
  IsAsciiLetter = isAsciiLetter,
  IsControl = function (c, index)
    if index then
      c = get(c, index)
    end
    return (c >=0 and c <= 31) or (c >= 127 and c <= 159)
  end,
  IsDigit = isDigit,
  IsLetter = isLetter,
  IsLetterOrDigit = function (c, index)
    if index then
      c = get(c, index)
    end
    return isDigit(c) or isLetter(c)
  end,
  IsLower = function (c, index)
    if index then
      c = get(c, index)
    end
    if c < 128 then
      return c >= 97 and c <= 122
    end
    return inRanges(lowerRanges, c)
  end,
  IsNumber = function (c, index)
    if index then
      c = get(c, index)
    end
    if c < 128 then
      return c >= 48 and c <= 57
    end
    return inRanges(numberRanges, c)
  end,
  IsPunctuation = function (c, index)
    if index then
      c = get(c, index)
    end
    if c < 128 then
      return (c >= 0x0021 and c <= 0x0023)
        or (c >= 0x0025 and c <= 0x002A)
        or (c >= 0x002C and c <= 0x002F)
        or (c >= 0x003A and c <= 0x003B)
        or (c >= 0x003F and c <= 0x0040)
        or (c >= 0x005B and c <= 0x005D)
        or c == 0x5F or c == 0x7B or c == 0x007D
    end
    return inRanges(punctuationRanges, c)
  end,
  IsSeparator = function (c, index)
    if index then
      c = get(c, index)
    end
    return (c >= 0x2000 and c <= 0x200A) or isSeparatorTable[c] == true
  end,
  IsSymbol = function (c, index)
    if index then
      c = get(c, index)
    end
    if c < 128 then
      return isSymbolTable[c] == true
    end
    return inRanges(symbolRanges, c)
  end,
  IsUpper = function (c, index)
    if index then
      c = get(c, index)
    end
    if c < 128 then
      return c >= 65 and c <= 90
    end
    return inRanges(upperRanges, c)
  end,
  IsWhiteSpace = function (c, index)
    if index then
      c = get(c, index)
    end
    return (c >= 0x2000 and c <= 0x200A) or (c >= 0x0009 and c <= 0x000d) or isWhiteSpace[c] == true
  end,
  Parse = function (s)
    if s == nil then
      throw(System.ArgumentNullException())
    end
    if #s ~= 1 then
      throw(System.FormatException())
    end
    return s:byte()
  end,
  TryParse = function (s)
    if s == nil or #s ~= 1 then
      return false, 0
    end
    return true, s:byte()
  end,
  ToLower = function (c)
    if c < 128 then
      return (c >= 65 and c <= 90) and c + 32 or c
    end
    return mapped(toLowerMap, c)
  end,
  ToUpper = function (c)
    if c < 128 then
      return (c >= 97 and c <= 122) and c - 32 or c
    end
    return mapped(toUpperMap, c)
  end,
  IsHighSurrogate = function (c, index)
    if index then
      c = get(c, index)
    end
    return c >= 0xD800 and c <= 0xDBFF
  end,
  IsLowSurrogate = function (c, index)
    if index then
      c = get(c, index)
    end
    return c >= 0xDC00 and c <= 0xDFFF
  end,
  IsSurrogate = function (c, index)
    if index then
      c = get(c, index)
    end
    return c >= 0xD800 and c <= 0xDFFF
  end,
  base = function (_, T)
    return { System.IComparable, System.IComparable_1(T), System.IEquatable_1(T) }
  end
})

local function isAsciiDigit(c)
  return c >= 48 and c <= 57
end

Char.IsAscii = function (c)
  return c <= 127
end
Char.IsAsciiDigit = isAsciiDigit
Char.IsAsciiLetterLower = function (c)
  return c >= 97 and c <= 122
end
Char.IsAsciiLetterUpper = function (c)
  return c >= 65 and c <= 90
end
Char.IsAsciiLetterOrDigit = function (c)
  return isAsciiLetter(c) or isAsciiDigit(c)
end
Char.IsAsciiHexDigit = function (c)
  return isAsciiDigit(c) or (c >= 65 and c <= 70) or (c >= 97 and c <= 102)
end
Char.IsAsciiHexDigitLower = function (c)
  return isAsciiDigit(c) or (c >= 97 and c <= 102)
end
Char.IsAsciiHexDigitUpper = function (c)
  return isAsciiDigit(c) or (c >= 65 and c <= 70)
end
-- As .NET's (uint)(c - min) <= (uint)(max - min).
Char.IsBetween = function (c, minInclusive, maxInclusive)
  local d, range = c - minInclusive, maxInclusive - minInclusive
  if (d < 0) == (range < 0) then
    return d <= range
  end
  return d >= 0
end
-- The value of a digit, fraction or other char that has one, as .NET, or -1.
Char.GetNumericValue = function (c, index)
  if index then
    c = get(c, index)
  end
  if c < 128 then
    return isAsciiDigit(c) and c - 48 or -1
  end
  return numeric(c)
end
Char.ToLowerInvariant = Char.ToLower
Char.ToUpperInvariant = Char.ToUpper

local ValueType = System.ValueType
local charMetaTable = setmetatable({ __index = ValueType, __call = Char.default }, ValueType)
setmetatable(Char, charMetaTable)
