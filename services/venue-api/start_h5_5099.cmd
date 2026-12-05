@echo off
chcp 65001 >nul
cd /d %~dp0
echo [GuilinEye] H5 + venue-api on http://192.168.89.220:5099  (Ctrl+C 停止)
"C:\Users\Administrator\AppData\Local\Programs\Python\Python311\python.exe" src\server.py --host 0.0.0.0 --port 5099 --db data\venue_test.db
pause
