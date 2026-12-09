<p align="center"><img src="Editor/icons/bacon-128.png" width="88" height="88" alt="โลโก้เบคอนพื้นเหลืองของ Gogi Screenshot"></p>
<h1 align="center">Gogi Screenshot</h1>
<p align="center"><a href="README.md">ไทย</a> · <a href="README.en.md">English</a> · <a href="README.ko.md">한국어</a></p>

<p align="center"><strong><a href="https://github.com/tj9911/Gogi-Screenshot/releases/download/v1.9.0/Gogi-Screenshot-v1.9.0-win-x64.zip">⬇ ดาวน์โหลด ZIP สำหรับ Windows · v1.9.0</a></strong></p>

แคปมอนิเตอร์เดียว ทุกมอนิเตอร์ หรือหน้าต่างที่เลือกบน Windows แล้วครอป ใส่ข้อความ หรือไฮไลต์ก่อนบันทึกเป็น PNG หรือ PDF แอปมีเมนูภาษาไทย อังกฤษ และเกาหลี

## ตัวอย่างหน้าแก้ไข

![หน้าแก้ไข Gogi Screenshot v1.9.0 เมนูภาษาไทย พร้อมข้อความและไฮไลต์สีเหลือง](docs/images/editor-v1.9.0-th.png)

## เริ่มใช้งาน

1. ดาวน์โหลด **Gogi-Screenshot-v1.9.0-win-x64.zip** จากปุ่มด้านบน แล้วกด **แตกไฟล์ทั้งหมด** ใน Windows
2. เปิด **Gogi Screenshot.exe** ในโฟลเดอร์ที่แตกไว้ เก็บโฟลเดอร์ `Editor` ไว้ข้างไฟล์ EXE
3. เลือก **แคปจอทันที**, **เลือกจอหรือหน้าต่าง** หรือ **แคปทุกจอ** เมื่อภาพเปิดขึ้น กดบันทึกได้เลย หรือแก้ไขก่อนตามต้องการ
4. ไปที่ **การตั้งค่า → ภาษาของแอป** เพื่อเปลี่ยนภาษา หรือตั้งคีย์ลัดจากเมนู **คีย์ลัด**

รองรับ Windows 11 หรือ Windows 10 รุ่น 2004 ขึ้นไป (x64) หากแอปขอ WebView2 ให้ติดตั้ง [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download)

## แชร์รูปด้วยลิงก์สั้น

การแคป แก้ไข และบันทึกภาพบนเครื่องใช้ได้ทันที ตั้งค่า Cloudflare เฉพาะเมื่อต้องการให้คนอื่นเปิดรูปผ่านลิงก์ แอปจะสร้างบริการและเก็บรูปในบัญชี Cloudflare ของคุณ ผู้รับเปิดลิงก์ในเบราว์เซอร์ได้เลย

### ตั้งค่า Cloudflare ครั้งแรก

1. ในแอปไปที่ **การตั้งค่า → เชื่อม Cloudflare → ตั้งค่า Cloudflare อัตโนมัติ** แล้วกด **เปิดหน้าสร้าง API Token**
2. ลงชื่อเข้าใช้ Cloudflare หรือสมัครบัญชี จากนั้นเลือก **Create Token → Create Custom Token** โทเค็นคือรหัสที่อนุญาตให้แอปสร้างบริการในบัญชีของคุณ เลือกสิทธิ์ระดับ **Account** ตามตารางด้านล่าง และเลือกเฉพาะบัญชีที่จะใช้ใน **Account Resources** [วิธีสร้าง API Token ของ Cloudflare](https://developers.cloudflare.com/fundamentals/api/get-started/create-token/)
3. เมื่อตั้งค่าโทเค็นเสร็จ ให้คัดลอกรหัสมาวางในแอปแล้วกด **ค้นหาบัญชี** เลือกบัญชีและชื่อหน้าเปิดภาพ แล้วกด **สร้างบริการและเชื่อมต่อ** แอปจะสร้าง Worker, พื้นที่เก็บรูป (KV), ฐานข้อมูลสำหรับยกเลิกลิงก์ (D1) และหน้า Pages ให้ เมื่อสำเร็จ คุณลบ API Token สำหรับตั้งค่าได้จาก Cloudflare การแชร์ประจำวันใช้รหัสอีกชุดที่แอปจัดการให้
4. ถ้าการตั้งค่าหยุดกลางทาง ให้ลองใหม่โดยเลือกบัญชีและชื่อหน้าเปิดภาพเดิม

| Account permission | Access |
| --- | --- |
| Account Settings | Read |
| Workers Scripts | Edit |
| Workers KV Storage | Edit |
| D1 | Edit |
| Cloudflare Pages | Edit |

### ส่งลิงก์ให้คนอื่น

1. เปิดภาพในตัวแก้ไขแล้วกด **คัดลอกลิงก์** เลือกอายุ 1, 6, 24 หรือ 72 ชั่วโมง หรือ **ไม่หมดอายุ**
2. กด **แชร์และคัดลอกลิงก์** เพื่ออัปโหลดภาพที่แก้ล่าสุดและคัดลอกลิงก์เต็ม จากนั้นกด **ทำลิงก์ให้สั้น** เพื่อคัดลอกลิงก์แบบ `https://ชื่อหน้าเว็บ.pages.dev/รหัส`
3. ถ้าต้องการปิดลิงก์ ให้ไปที่ **การตั้งค่า → ลิงก์ที่แชร์ → ยกเลิกแชร์** ลิงก์เต็มกับลิงก์สั้นของภาพเดียวกันจะปิดพร้อมกัน

แอปอัปโหลดเฉพาะเมื่อกดแชร์ ภาพแชร์รองรับสูงสุด 20 MB เมื่อทำลิงก์สั้น Worker ในบัญชีของคุณเก็บกุญแจเปิดภาพตามอายุที่ตั้งไว้ ผู้ที่ได้รับลิงก์สามารถเปิดภาพได้ตราบใดที่ลิงก์ยังใช้งานอยู่

## สร้างจากซอร์ส

เปิด PowerShell ในโฟลเดอร์โปรเจกต์บน Windows ที่มี .NET SDK 8 แล้วรัน

```powershell
dotnet publish .\GogiScreenCapture.csproj -c Release -r win-x64 --self-contained true -o .\publish
```

เปิด `Gogi Screenshot.exe` จากโฟลเดอร์ `publish` ผู้ที่ต้องการสร้าง Cloudflare ด้วยตนเองดู [คู่มือ ShareService (ไทย)](ShareService/README.md)
