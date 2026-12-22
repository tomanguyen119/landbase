# LandCore – cấu hình máy chủ Windows Server 2016 + IIS + SQL Server 2014 (ADR-107). KHÔNG chứa bí mật.
# Sao chép thành landcore.settings.psd1 (cùng thư mục) rồi sửa các giá trị <...>. Mọi script nhận -SettingsFile <đường dẫn>.
# Bí mật (chuỗi kết nối, khóa ký JWT, khóa PII, mật khẩu SMTP, khóa nhà cung cấp) đặt bằng set-secrets.ps1 vào tệp JSON có ACL riêng
# (Paths.ConfigDir\api.json, worker.json) – script từ chối tệp này nếu có tên khóa giống bí mật.
@{
    Site = @{
        SiteName        = 'LandCore'
        AppPoolName     = 'LandCore'                 # danh tính riêng: IIS AppPool\LandCore (ApplicationPoolIdentity)
        HostName        = 'erp.example.vn'           # <tên miền thật>; bản ghi DNS A → máy chủ này
        CertThumbprint  = ''                         # thumbprint chứng chỉ trong Cert:\LocalMachine\My (trống = gắn sau, xem hướng dẫn Bước 5)
        RootPath        = 'C:\LandCore'              # releases\ (mỗi bản một thư mục), maintenance\ – KHÔNG chứa dữ liệu
        LocalHealthPort = 8080                       # binding http://127.0.0.1:8080 chỉ cho chính máy chủ (deploy kiểm tra /health/ready)
        KeepReleases    = 5                          # số bản giữ lại để quay lui
    }

    Worker = @{
        ServiceName = 'LandCoreWorker'               # dịch vụ Windows chạy job nền (Hangfire); danh tính NT SERVICE\LandCoreWorker
        DisplayName = 'LandCore Worker (job nền)'
        DependsOn   = 'MSSQLSERVER'                  # SQL Server cùng máy: dịch vụ chờ SQL khởi động; SQL ở máy khác: ''
    }

    Paths = @{
        ConfigDir     = 'C:\ProgramData\LandCore\config'   # api.json, worker.json (bí mật, ACL riêng), migration.secret (DPAPI)
        DocumentsRoot = 'D:\LandCoreData\documents'        # kho tệp tài liệu (Documents__LocalRoot) – ngoài RootPath, nên ở ổ riêng
        LogsDir       = 'D:\LandCoreData\logs'             # api\, worker\, deploy\, backup\ – log JSON xoay vòng
    }

    Database = @{
        Name        = 'LandBase'                      # tên CSDL
        RuntimeUser = 'landbase_api'                  # login runtime của API (vai trò landbase_runtime, không db_owner)
        SystemUser  = 'landbase_worker'               # login của Worker (landbase_runtime + landbase_system)
        # login migration (landbase_migrator, db_owner của riêng CSDL này) chỉ nằm trong migration.secret (DPAPI) – deploy.ps1 dùng
    }

    # Thiết lập chung cho API và Worker (không bí mật). ASP.NET Core đọc A__B thành A:B.
    CommonEnvironment = @{
        DOTNET_ENVIRONMENT                                  = 'Production'
        ASPNETCORE_ENVIRONMENT                              = 'Production'
        Logging__LogLevel__Default                          = 'Information'
        'Logging__LogLevel__Microsoft.AspNetCore'           = 'Warning'
        'Logging__LogLevel__System.Net.Http.HttpClient'     = 'Warning'
        Logging__Console__FormatterName                     = 'json'
        Logging__Console__FormatterOptions__IncludeScopes   = 'true'
        Logging__Console__FormatterOptions__UseUtcTimestamp = 'true'
        Logging__Console__FormatterOptions__TimestampFormat = 'yyyy-MM-ddTHH:mm:ss.fffZ'
        Logging__File__MaxFileSizeMB                        = '50'
        Logging__File__RetainedFileCount                    = '60'
        Logging__EventLog__LogLevel__Default                = 'Warning'
        Database__CommandTimeoutSeconds                     = '30'
        Email__Host                                         = ''          # vd. smtp.congty.vn (trống = không gửi e-mail)
        Email__Port                                         = '587'
        Email__EnableSsl                                    = 'true'
        Email__UserName                                     = ''
        Email__From                                         = ''          # vd. no-reply@congty.vn
        Email__SendNotifications                            = 'false'
        Metrics__Port                                       = '0'         # 0 = tắt /metrics (không có Prometheus trên Windows)
    }

    # Chỉ API (biến môi trường của application pool, trong applicationHost.config). install-iis.ps1 tự thêm Hosting__SecretsFile,
    # Logging__File__Path, Logging__EventLog__SourceName, Documents__LocalRoot.
    ApiEnvironment = @{
        Auth__PublicWebUrl                  = 'https://erp.example.vn'   # = https://<HostName>
        Auth__DefaultTenantCode             = ''                         # ADR-128: mã doanh nghiệp của tên miền này (1 tên miền = 1 công ty) –
                                                                         # màn hình đăng nhập không hỏi mã; trống = hỏi mã như cũ
        AllowedHosts                        = 'erp.example.vn;127.0.0.1;localhost'
        Documents__Storage                  = 'Local'
        Documents__MaxFileBytes             = '52428800'                 # 50 MB – IIS cho phép 52 MiB (web.config)
        Documents__ClamAvHost               = ''                         # máy quét ClamAV (nếu có); trống = tệp lưu với trạng thái NOT_SCANNED
        Documents__ClamAvPort               = '3310'
        Deployment__Mode                    = 'SINGLE_CUSTOMER'
        Deployment__OperatorTenantCode      = ''
        RateLimit__AuthPerMinute            = '10'
        RateLimit__PublicSharePerMinute     = '30'
        ApiKeys__PermitPerMinute            = '600'
        Idempotency__Enforce                = 'true'
        Automation__Enabled                 = 'true'
        ReportSchedules__Enabled            = 'true'
        Realtime__Enabled                   = 'true'
        Observability__TrustRequestIdHeader = 'false'                    # IIS in-process: không có proxy phía trước gửi X-Request-Id
        Messaging__Sms__Provider            = ''
        Messaging__Sms__BrandName           = ''
        Messaging__Sms__SmsType             = ''
        Messaging__Sms__BaseUrl             = ''
        Messaging__Zalo__AppId              = ''
    }

    # Chỉ Worker (registry của dịch vụ). install-iis.ps1 tự thêm Hosting__SecretsFile, Hosting__ServiceName, Logging__File__Path,
    # Logging__EventLog__SourceName. Least privilege: Worker không nhận khóa JWT / PII / kho tệp.
    WorkerEnvironment = @{
        Jobs__WorkerCount    = '4'
        Outbox__MaxAttempts  = '10'
    }

    # Sao lưu (backup\install-backup-jobs.ps1, backup\backup-files.ps1, backup\restore-*.ps1).
    Backup = @{
        SqlInstance          = 'localhost'                # tên instance SQL Server (mặc định: localhost)
        BackupDir            = 'D:\SqlBackup\LandBase'     # thư mục trên máy SQL Server; tài khoản dịch vụ SQL Server phải ghi được
        Compression          = $true                      # Standard có nén backup
        EncryptCertificate   = ''                         # tên certificate mã hóa backup (tùy chọn; sao lưu certificate + khóa riêng ra két!)
        LocalRetentionDays   = 7
        OffsiteDir           = ''                         # vd. \\nas01\landcore-backup\sql – bản sao ngoài máy chủ (trống = chưa có: KHÔNG đạt yêu cầu DR)
        OffsiteRetentionDays = 35
        DocumentsBackupDir   = ''                         # vd. \\nas01\landcore-backup\documents – sao chép tăng dần kho tệp
        TaskUser             = 'SYSTEM'                   # tài khoản chạy tác vụ sao chép; NAS ngoài domain cần tài khoản riêng (hướng dẫn Bước 12)
    }
}
