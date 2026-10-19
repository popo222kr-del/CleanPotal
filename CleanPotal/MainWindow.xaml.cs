using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CleanPotal.StatusBoard.Views;
using System.Windows.Threading;

namespace CleanPotal
{
    public partial class MainWindow : Window
    {
        private string _currentViewName = "Portal";
        private HandoverView? _handoverView;
        private HandoverView? _weeklyHandoverView;
        private ScheduleBoardView? _scheduleBoardView;
        private TeamScheduleView? _teamScheduleView;
        private WeeklyReportView? _weeklyReportView;
        private ProductionMeetingView? _productionMeetingView;
        private ReportAutomationView? _reportAutomationView;
        private DispatchCertificateBatchView? _dispatchCertificateBatchView;
        private ProdReqView? _prodReqView;
        private PersonalMemoView? _personalMemoView;
        private FieldChecklistView? _fieldChecklistView;
        private FieldInventoryView? _fieldInventoryView;
        private EquipmentAnalysisView? _equipmentAnalysisView;
        private EduDashboardView? _eduDashboardView;
        private WorkAssignmentView? _workAssignmentView;
        private QuotationView? _quotationView;
        private BrokenManagementView? _brokenMgmtView;
        private DocSearchView? _docSearchView;
        private WfStandardConverterView? _wfConverterView;
        private MaterialLogisticsView? _materialLogisticsView;
        private ProductionBoardView? _productionBoardView;
        private DongtanLogisticsView? _dongtanLogisticsView;

        private bool _isUpdatingNav = false;
        private bool _isSidebarOpen = true;

        private bool TryNavigateAway()
        {
            if (MainContent.Content is ProductionMeetingView pm)
                return pm.ConfirmDiscardIfDirty();
            if (MainContent.Content is CleanPotal.StatusBoard.Views.MaterialLogisticsView ml)
                return ml.ConfirmDiscardIfDirty();
            return true;
        }

        // 창 종료 시 미저장 변경 확인
        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!TryNavigateAway()) e.Cancel = true;
        }

        private DispatcherTimer? _pollingTimer;
        private int _unreadReqCount = 0;

        public MainWindow()
        {
            InitializeComponent();
            WindowState = WindowState.Maximized;

            if (SessionManager.IsLoggedIn)
            {
                string realName = SessionManager.CurrentRealName ?? "";
                LoginUserNameText.Text = string.IsNullOrEmpty(realName) ? "사용자" : realName;
                AvatarText.Text = string.IsNullOrEmpty(realName) ? "?" : realName.Substring(0, 1);

                string team = SessionManager.CurrentTeamName ?? "소속없음";
                string id = SessionManager.CurrentUsername ?? "";
                LoginUserRoleText.Text = string.IsNullOrEmpty(id) ? team : $"{id} · {team}";
                StatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#10B981"));
            }
            else
            {
                LoginUserNameText.Text = "로그인 정보 없음";
                AvatarText.Text = "?";
                LoginUserRoleText.Text = "오프라인";
                StatusDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            }

            BtnCommandNotice.Click += BtnCommandNotice_Click;
            BtnCommandSecondary.Click += BtnCommandSecondary_Click;
            BtnCommandVendor.Click += BtnCommandVendor_Click;
            this.Closing += MainWindow_Closing;

            // 🚀 시작 성능: 예전엔 초기화 메서드마다 NAS(SMB) SQLite 연결을 새로 열어
            //   로그인 직후 창이 뜨기 전 연결을 7번 열었다. 이제 연결 하나를 열어
            //   모든 테이블 초기화에 재사용해 네트워크 왕복을 크게 줄인다.
            using (var startupConn = DatabaseHelper.GetConnection())
            {
                DatabaseHelper.InitializeDatabase(startupConn);
                CleanPotal.StatusBoard.Repositories.StatusBoardRepository.InitializeTables(startupConn);
            }

            // 버전 표시
            VersionText.Text = GetAppVersion();

            this.Loaded += (s, e) => {
                ShowPortal();
                InitializePollingTimer();
                ApplyAdminMenuVisibility();
            };
        }

        private void InitializePollingTimer()
        {
            string username = SessionManager.CurrentUsername ?? "";
            if (!string.IsNullOrEmpty(username))
                DatabaseHelper.InitProdReqReadStateIfNew(username);

            _pollingTimer = new DispatcherTimer();
            _pollingTimer.Interval = TimeSpan.FromSeconds(15);
            _pollingTimer.Tick += PollingTimer_Tick;
            _pollingTimer.Start();
        }

        private bool _pollBusy;   // 틱 중복 실행 방지(NAS 지연 시 누적 방지)

        private async void PollingTimer_Tick(object? sender, EventArgs e)
        {
            if (_pollBusy) return;   // 이전 틱이 아직 처리 중이면 이번 틱은 건너뜀
            _pollBusy = true;
            try
            {
                // ⚠️ NAS(SMB) SQLite 조회를 UI 스레드에서 하면 네트워크 지연 시 화면이 통째로 멈춘다.
                //    미읽음 배지 조회는 백그라운드(Task.Run)로 돌리고, UI 갱신만 메인 스레드에서 한다.
                string username = SessionManager.CurrentUsername ?? "";
                if (!string.IsNullOrEmpty(username))
                {
                    int unread = -1;
                    try { unread = await Task.Run(() => DatabaseHelper.GetUnreadProdReqCount(username)); }
                    catch { unread = -1; }

                    if (unread >= 0)   // 조회 성공 시에만 반영(실패/지연 시 조용히 건너뜀)
                    {
                        int prev = _unreadReqCount;
                        _unreadReqCount = unread;
                        UpdateBadge();
                        if (unread > prev && _currentViewName != "ProdReq")
                            ShowToast($"새로운 요청사항 {unread - prev}건이 등록되었습니다.");
                    }
                }

                // 현재 화면 자동 갱신(각 View 의 TryRefresh 는 내부에서 미저장/입력 중이면 스스로 건너뜀)
                try
                {
                    switch (MainContent.Content)
                    {
                        case ProdReqView pv:                    pv.TryRefresh(); break;
                        case TeamScheduleView tsv:              tsv.TryRefresh(); break;
                        case ProductionMeetingView pm:          pm.TryRefresh(); break;
                        case PersonalMemoView memo:             memo.TryRefresh(); break;
                        case FieldChecklistView fc:             fc.RefreshDashboardCounters(); break;
                        case DispatchCertificateBatchView dc:   dc.LoadHistoryData(); break;
                        case EduDashboardView ed:               ed.TryRefresh(); break;
                        case HandoverView hv:                   hv.TryRefresh(); break;
                        case WeeklyReportView wr:               wr.TryRefresh(); break;
                        case BrokenManagementView bm:           bm.TryRefresh(); break;
                    }
                }
                catch { }
            }
            finally { _pollBusy = false; }
        }

        private void UpdateBadge()
        {
            if (_unreadReqCount > 0)
            {
                BadgeProdReq.Visibility = Visibility.Visible;
                BadgeProdReqText.Text = _unreadReqCount > 99 ? "99+" : _unreadReqCount.ToString();
                BadgeExpanderProduction.Visibility = Visibility.Visible;
            }
            else
            {
                BadgeProdReq.Visibility = Visibility.Collapsed;
                BadgeExpanderProduction.Visibility = Visibility.Collapsed;
            }
        }

        private void ShowToast(string message)
        {
            ToastMessage.Text = message;
            ToastNotification.Visibility = Visibility.Visible;

            var hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            hideTimer.Tick += (s, e) => {
                ToastNotification.Visibility = Visibility.Collapsed;
                hideTimer.Stop();
            };
            hideTimer.Start();
        }

        private void CloseToast_Click(object sender, RoutedEventArgs e) => ToastNotification.Visibility = Visibility.Collapsed;

        // 🔥 내 계정 수정 모달 열기
        private void BtnOpenAccountEdit_Click(object sender, RoutedEventArgs e)
        {
            AccountEditWindow editWin = new AccountEditWindow { Owner = this };
            if (editWin.ShowDialog() == true)
            {
                LoginUserNameText.Text = SessionManager.CurrentRealName;
                AvatarText.Text = SessionManager.CurrentRealName.Substring(0, 1);
            }
        }

        // 🔥 로그아웃 기능 추가
        private void BtnLogout_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("현재 계정에서 로그아웃 하시겠습니까?", "로그아웃 확인", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                SessionManager.Logout(); // 정보 삭제

                LoginWindow loginWin = new LoginWindow();
                loginWin.Show();

                this.Close();
            }
        }

        private void HeaderSearchBox_TextChanged(object sender, TextChangedEventArgs e) { if (MainContent.Content is PortalView pv) pv.FilterAndBind(HeaderSearchBox.Text); }
        private void BtnToggleSidebar_Click(object sender, RoutedEventArgs e) { if (_isSidebarOpen) CloseSidebar(); else OpenSidebar(); }

        private void OpenSidebar()
        {
            if (_isSidebarOpen) return;
            _isSidebarOpen = true;
            BtnToggleSidebar.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2563EB"));
            AnimateSidebarWidth(240);
            RestoreActiveExpander();
            ToggleSectionHeaders(Visibility.Visible); // 🎨 섹션 헤더 표시
        }

        private void CloseSidebar()
        {
            if (!_isSidebarOpen) return;
            _isSidebarOpen = false;
            BtnToggleSidebar.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
            AnimateSidebarWidth(64);

            _isUpdatingNav = true;
            ExpanderAttendance.IsExpanded = false; ExpanderProduction.IsExpanded = false;
            ExpanderFieldInspection.IsExpanded = false;
            ExpanderOffice.IsExpanded = false; ExpanderEtc.IsExpanded = false;
            ExpanderAdmin.IsExpanded = false;
            _isUpdatingNav = false;
            ToggleSectionHeaders(Visibility.Collapsed); // 🎨 접을 땐 섹션 헤더 숨김
        }

        // 관리자 전용 메뉴 표시 여부 적용
        private void ApplyAdminMenuVisibility()
        {
            // 관리자 영역(사용자 계정 관리)은 마스터(1004)만
            bool isMaster = SessionManager.IsMasterAdmin;
            var masterVis = isMaster ? Visibility.Visible : Visibility.Collapsed;
            if (SectionHeaderAdmin != null) SectionHeaderAdmin.Visibility = masterVis;
            if (ExpanderAdmin != null) ExpanderAdmin.Visibility = masterVis;

            // OFFICE 업무 메뉴 전체는 OFFICE 팀(또는 마스터)만 열람 가능
            if (ExpanderOffice != null)
                ExpanderOffice.Visibility = IsOfficeTeam() ? Visibility.Visible : Visibility.Collapsed;

            // OFFICE 업무 내 교육 메뉴 가시성
            bool canEditEdu = SessionManager.CanManageSchedule || isMaster;
            bool canViewEdu = canEditEdu || IsOfficeTeam();
            if (BtnNavEduDashboard != null) BtnNavEduDashboard.Visibility = canViewEdu ? Visibility.Visible : Visibility.Collapsed;
            // 개인별 업무 분장표: 편집 권한자 + 임원(열람)
            if (BtnNavWorkAssignment != null) BtnNavWorkAssignment.Visibility = (canEditEdu || IsExecutive()) ? Visibility.Visible : Visibility.Collapsed;

            // 웹 이관 완료: 마스터 외 사용자는 업무 파일 통합 관리 · 개인 메모장 · 기타만 사용.
            // 위 개별 규칙보다 뒤에 두어 항상 우선 적용되게 한다.
            if (IsWebMigratedUser)
            {
                ExpanderStatusBoard.Visibility = Visibility.Collapsed;
                GridNavProduction.Visibility = Visibility.Collapsed;   // 현장 인수인계 + 알림 배지
                ExpanderFieldInspection.Visibility = Visibility.Collapsed;
                ExpanderOffice.Visibility = Visibility.Collapsed;
                BtnNavTeamSchedule.Visibility = Visibility.Collapsed;  // 일정관리는 개인 메모장만 남김
            }
        }

        private static bool IsWebMigratedUser => !SessionManager.IsMasterAdmin;

        // 임원 판별은 SessionManager.IsExecutive 단일 소스 사용
        private static bool IsExecutive() => SessionManager.IsExecutive;

        // OFFICE 팀 · 시스템 마스터 · 임원(직위)인지 여부 → OFFICE 업무 열람 가능
        private static bool IsOfficeTeam()
            => SessionManager.CurrentTeamName == "Office"
            || SessionManager.IsMasterAdmin
            || IsExecutive();

        // OFFICE 업무 기능 접근 가드 — OFFICE 팀/임원이 아니면 차단
        private bool CanOpenOfficeFeature()
        {
            if (!IsOfficeTeam())
            {
                MessageBox.Show("OFFICE 업무 메뉴는 OFFICE 팀·임원만 열람할 수 있습니다.", "접근 권한 제한", MessageBoxButton.OK, MessageBoxImage.Stop);
                return false;
            }
            return true;
        }

        // 🎨 섹션 헤더(MAIN/WORKSPACE/TOOLS) Visibility 일괄 제어
        private void ToggleSectionHeaders(Visibility visibility)
        {
            if (SectionHeaderMain != null) SectionHeaderMain.Visibility = visibility;
            if (SectionHeaderWorkspace != null) SectionHeaderWorkspace.Visibility = visibility;
            if (SectionHeaderTools != null) SectionHeaderTools.Visibility = visibility;
            // ADMIN 헤더는 마스터(1004)만 표시
            if (SectionHeaderAdmin != null && SessionManager.IsMasterAdmin)
                SectionHeaderAdmin.Visibility = visibility;
        }

        private void AnimateSidebarWidth(double toWidth)
        {
            var anim = new DoubleAnimation { To = toWidth, Duration = TimeSpan.FromSeconds(0.15), DecelerationRatio = 0.9 };
            SidebarBorder.BeginAnimation(FrameworkElement.WidthProperty, anim);
        }

        private void RestoreActiveExpander()
        {
            _isUpdatingNav = true;
            if (_currentViewName == "Report" || _currentViewName == "DispatchCert" || _currentViewName == "DocSearch") ExpanderEtc.IsExpanded = true;
            else if (_currentViewName == "Handover" || _currentViewName == "WeeklyHandover" || _currentViewName == "ProdReq" || _currentViewName == "Schedule") ExpanderProduction.IsExpanded = true;
            else if (_currentViewName == "TeamSchedule") ExpanderAttendance.IsExpanded = true;
            else if (_currentViewName == "Quotation" || _currentViewName == "WeeklyReport") ExpanderOffice.IsExpanded = true;
            else if (_currentViewName == "PersonalTask") ExpanderProduction.IsExpanded = true;
            else if (_currentViewName == "FieldChecklist" || _currentViewName == "FieldInventory" || _currentViewName == "EquipAnalysis") ExpanderFieldInspection.IsExpanded = true;
            else if (_currentViewName == "EduDashboard" || _currentViewName == "WorkAssignment") ExpanderOffice.IsExpanded = true;
            else if (_currentViewName == "BrokenMgmt") ExpanderOffice.IsExpanded = true;
            else if (_currentViewName == "MaterialLogistics" || _currentViewName == "ProductionBoard" || _currentViewName == "DongtanLogistics") ExpanderStatusBoard.IsExpanded = true;
            _isUpdatingNav = false;
        }

        private void ExpanderStatusBoard_Expanded(object sender, RoutedEventArgs e) { OpenSidebar(); if (!_isUpdatingNav && _currentViewName != "MaterialLogistics" && _currentViewName != "ProductionBoard" && _currentViewName != "DongtanLogistics") OpenMaterialLogistics_Click(sender, e); }
        private void ExpanderAttendance_Expanded(object sender, RoutedEventArgs e)
        {
            OpenSidebar();
            if (_isUpdatingNav) return;
            // 웹 이관 사용자에게는 세정팀 일정 달력이 숨겨져 있으므로 개인 메모장으로 연다.
            if (IsWebMigratedUser) { if (_currentViewName != "PersonalMemo") OpenPersonalMemo_Click(sender, e); }
            else if (_currentViewName != "TeamSchedule") OpenTeamSchedule(sender, e);
        }
        private void ExpanderProduction_Expanded(object sender, RoutedEventArgs e) { OpenSidebar(); if (!_isUpdatingNav && _currentViewName != "Handover" && _currentViewName != "WeeklyHandover" && _currentViewName != "PersonalTask" && _currentViewName != "ProdReq" && _currentViewName != "Schedule") OpenHandover(sender, e); }
        private void ExpanderOffice_Expanded(object sender, RoutedEventArgs e) { OpenSidebar(); if (!_isUpdatingNav && _currentViewName != "Quotation" && _currentViewName != "WeeklyReport" && _currentViewName != "PersonalTask" && _currentViewName != "EduDashboard" && _currentViewName != "WorkAssignment" && _currentViewName != "BrokenMgmt") OpenQuotation_Click(sender, e); }
        private void ExpanderEtc_Expanded(object sender, RoutedEventArgs e) { OpenSidebar(); if (!_isUpdatingNav && _currentViewName != "Report" && _currentViewName != "DispatchCert" && _currentViewName != "DocSearch" && _currentViewName != "WfConverter") OpenReport_Click(sender, e); }
        private void ExpanderFieldInspection_Expanded(object sender, RoutedEventArgs e) { OpenSidebar(); if (!_isUpdatingNav && _currentViewName != "FieldChecklist" && _currentViewName != "FieldInventory" && _currentViewName != "EquipAnalysis") OpenEquipAnalysis_Click(sender, e); }
        private void ExpanderAdmin_Expanded(object sender, RoutedEventArgs e) { OpenSidebar(); }

        private void OpenPortal(object sender, RoutedEventArgs e) { OpenSidebar(); ShowPortal(); }
        private void OpenHandover(object sender, RoutedEventArgs e) { OpenSidebar(); ShowHandover(); }
        private void OpenWeeklyHandover_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowWeeklyHandover(); }
        private void OpenSchedule(object sender, RoutedEventArgs e) { OpenSidebar(); ShowSchedule(); }
        private void OpenTeamSchedule(object sender, RoutedEventArgs e) { OpenSidebar(); ShowTeamSchedule(); }
        private void OpenProdReq_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowProdReq(); }

        private void OpenQuotation_Click(object sender, RoutedEventArgs e)
        {
            OpenSidebar();
            if (!CanOpenOfficeFeature()) return;
            ShowQuotation();
        }

        private void OpenWeeklyReport_Click(object sender, RoutedEventArgs e)
        {
            OpenSidebar();
            if (!CanOpenOfficeFeature()) return;
            if (!AuthManager.CheckAuth(PermissionType.WeeklyReport)) return;
            ShowWeeklyReport();
        }

        private void OpenPersonalTask_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowPersonalTask(); }

        private bool CanOpenEtcOfficeFeature() => AuthManager.CheckAuth(PermissionType.EtcMenu);

        private bool CanOpenAdminFeature()
        {
            if (!SessionManager.IsMasterAdmin)
            {
                MessageBox.Show("해당 기능은 시스템 관리자(마스터)만 사용할 수 있습니다.", "접근 권한 제한", MessageBoxButton.OK, MessageBoxImage.Stop);
                return false;
            }
            return true;
        }

        private bool CanOpenEduDashboard()
        {
            bool isMaster = SessionManager.IsMasterAdmin;
            bool ok = SessionManager.CanManageSchedule || isMaster || SessionManager.CurrentTeamName == "Office" || IsExecutive();
            if (!ok) { MessageBox.Show("접근 권한이 없습니다.", "접근 제한", MessageBoxButton.OK, MessageBoxImage.Stop); return false; }
            return true;
        }

        private bool CanOpenWorkAssignment()
        {
            bool ok = SessionManager.CanManageSchedule || SessionManager.IsMasterAdmin || IsExecutive();
            if (!ok) { MessageBox.Show("교육 관리 권한이 필요합니다.", "접근 제한", MessageBoxButton.OK, MessageBoxImage.Stop); return false; }
            return true;
        }

        private void OpenEduDashboard_Click(object sender, RoutedEventArgs e)
        {
            OpenSidebar();
            if (!CanOpenEduDashboard()) return;
            ShowEduDashboard();
        }

        private void OpenWorkAssignment_Click(object sender, RoutedEventArgs e)
        {
            OpenSidebar();
            if (!CanOpenWorkAssignment()) return;
            ShowWorkAssignment();
        }

        private void ShowEduDashboard()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "EduDashboard";
            ApplySectionMeta("교육 현황 대시보드", "연도별 교육 계획 현황과 이수 진행률을 확인합니다.");
            UpdateNavSelection("EduDashboard");
            if (_eduDashboardView == null) _eduDashboardView = new EduDashboardView();
            else _eduDashboardView.TryRefresh();
            MainContent.Content = _eduDashboardView;
            HideAllHeaderButtons();
        }

        private void ShowWorkAssignment()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "WorkAssignment";
            ApplySectionMeta("개인별 업무 분장표", "팀원별 업무 내용, 기본 교육 기록, 기관 계정을 관리합니다.");
            UpdateNavSelection("WorkAssignment");
            if (_workAssignmentView == null) _workAssignmentView = new WorkAssignmentView();
            else _workAssignmentView.TryRefresh();
            MainContent.Content = _workAssignmentView;
            HideAllHeaderButtons();
        }

        private void OpenBrokenMgmt_Click(object sender, RoutedEventArgs e)
        {
            OpenSidebar();
            if (!CanOpenOfficeFeature()) return;
            if (!AuthManager.CheckAuth(PermissionType.BrokenMgmt)) return;
            ShowBrokenMgmt();
        }

        private void ShowBrokenMgmt()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "BrokenMgmt";
            ApplySectionMeta("BROKEN 관리", "파손 이력 현황 및 팀별 성과 보상 현황을 관리합니다.");
            UpdateNavSelection("BrokenMgmt");
            if (_brokenMgmtView == null) _brokenMgmtView = new BrokenManagementView();
            else _brokenMgmtView.TryRefresh();
            MainContent.Content = _brokenMgmtView;
            HideAllHeaderButtons();
        }

        private void OpenUserManagement_Click(object sender, RoutedEventArgs e)
        {
            if (!CanOpenAdminFeature()) return;
            new UserManagementWindow { Owner = this }.ShowDialog();
        }

        private void OpenDocSearch_Click(object sender, RoutedEventArgs e)
        {
            OpenSidebar();
            ShowDocSearch();
        }

        private void ShowDocSearch()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "DocSearch";
            ApplySectionMeta("문서 검색", "등록한 문서들 중 입력한 단어가 포함된 내용을 빠르게 찾아줍니다.");
            UpdateNavSelection("DocSearch");
            if (_docSearchView == null) _docSearchView = new DocSearchView();
            else _docSearchView.TryRefresh();
            MainContent.Content = _docSearchView;
            HideAllHeaderButtons();
        }

        private void OpenWfConverter_Click(object sender, RoutedEventArgs e)
        {
            OpenSidebar();
            ShowWfConverter();
        }

        private void ShowWfConverter()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "WfConverter";
            ApplySectionMeta("문서 개정작업", "마스터 파일 기반으로 표준 문서를 모표준+부속서 체계로 일괄 개정합니다.");
            UpdateNavSelection("WfConverter");
            if (_wfConverterView == null) _wfConverterView = new WfStandardConverterView();
            else _wfConverterView.TryRefresh();
            MainContent.Content = _wfConverterView;
            HideAllHeaderButtons();
        }

        private void OpenDispatchCert_Click(object sender, RoutedEventArgs e) { OpenSidebar(); if (!CanOpenEtcOfficeFeature()) return; ShowDispatchCert(); }
        private void OpenReport_Click(object sender, RoutedEventArgs e) { OpenSidebar(); if (!CanOpenEtcOfficeFeature()) return; ShowReport(); }
        private void OpenPersonalMemo_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowPersonalMemo(); }
        private void OpenFieldChecklist_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowFieldChecklist(); }
        private void OpenFieldInventory_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowFieldInventory(); }
        private void OpenEquipAnalysis_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowEquipAnalysis(); }
        private void OpenMaterialLogistics_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowMaterialLogistics(); }
        private void OpenProductionBoard_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowProductionBoard(); }
        private void OpenDongtanLogistics_Click(object sender, RoutedEventArgs e) { OpenSidebar(); ShowDongtanLogistics(); }
        private void BtnCommandVendor_Click(object sender, RoutedEventArgs e) { if (!AuthManager.CheckAuth(PermissionType.Vendors)) return; new VendorManagerWindow { Owner = this }.ShowDialog(); }

        private void ManagePortalLinks_Click(object sender, RoutedEventArgs e)
        {
            if (!AuthManager.CheckAuth(PermissionType.Files)) return;
            new PortalManagerWindow { Owner = this }.ShowDialog();
            if (_currentViewName == "Portal") ShowPortal();
        }

        private void ApplySectionMeta(string title, string description)
        {
            CurrentSectionTitleText.Text = title;
            CurrentSectionDescriptionText.Text = description;
            CurrentSectionDescriptionText.Visibility = string.IsNullOrEmpty(description) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void HideAllHeaderButtons()
        {
            HeaderSearchBoxArea.Visibility = Visibility.Collapsed;
            if (HeaderCalendarControlArea != null) HeaderCalendarControlArea.Visibility = Visibility.Collapsed;
            HeaderSearchBox.Text = "";

            BtnCommandPrimary.Visibility = Visibility.Collapsed; BtnCommandNotice.Visibility = Visibility.Collapsed;
            BtnCommandSecondary.Visibility = Visibility.Collapsed; BtnCommandVendor.Visibility = Visibility.Collapsed;
            BtnCommandRecipeManage.Visibility = Visibility.Collapsed; BtnCommandCapture.Visibility = Visibility.Collapsed; BtnCommandMultiCapture.Visibility = Visibility.Collapsed;
            BtnCommandUndo.Visibility = Visibility.Collapsed;
            BtnCommandReset.Visibility = Visibility.Collapsed; BtnCommandNewReq.Visibility = Visibility.Collapsed;
        }

        private void ShowPortal()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "Portal";
            ApplySectionMeta("업무 파일 통합 관리", "자주 사용하는 파일과 폴더를 빠르게 실행합니다.");
            UpdateNavSelection("Portal");
            MainContent.Content = new PortalView();
            HideAllHeaderButtons(); HeaderSearchBoxArea.Visibility = Visibility.Visible;
            BtnCommandPrimary.Content = "파일 관리자"; BtnCommandPrimary.Visibility = Visibility.Visible;
        }

        private void ShowReport()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "Report";
            ApplySectionMeta("성적서 자동 변환", "NAS 서버의 성적서 엑셀 파일을 복사하고 S/N 이름으로 PDF를 일괄 변환합니다.");
            UpdateNavSelection("Report");
            if (_reportAutomationView == null) _reportAutomationView = new ReportAutomationView();
            MainContent.Content = _reportAutomationView;
            HideAllHeaderButtons();
        }

        private void ShowHandover()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "Handover";
            ApplySectionMeta("현장 업무 인수인계", "업체별 진행 상황을 기록하고 배차를 관리합니다.");
            UpdateNavSelection("Handover");
            if (_handoverView == null) _handoverView = new HandoverView();
            else _handoverView.TryRefresh();
            MainContent.Content = _handoverView;
            HideAllHeaderButtons();
            BtnCommandNotice.Content = "공지 관리"; BtnCommandNotice.Visibility = Visibility.Visible;
            BtnCommandSecondary.Content = "완료 목록 조회"; BtnCommandSecondary.Visibility = Visibility.Visible;
            BtnCommandVendor.Content = "업체 정보 관리"; BtnCommandVendor.Visibility = Visibility.Visible;
        }

        private void ShowWeeklyHandover()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "WeeklyHandover";
            ApplySectionMeta("주간세정 현황", "주간팀 담당 업체의 진행 상황을 기록하고 배차를 관리합니다.");
            UpdateNavSelection("WeeklyHandover");
            if (_weeklyHandoverView == null) _weeklyHandoverView = new HandoverView(weeklyMode: true);
            else _weeklyHandoverView.TryRefresh();
            MainContent.Content = _weeklyHandoverView;
            HideAllHeaderButtons();
            BtnCommandSecondary.Content = "완료 목록 조회"; BtnCommandSecondary.Visibility = Visibility.Visible;
            BtnCommandVendor.Content = "업체 정보 관리"; BtnCommandVendor.Visibility = Visibility.Visible;
        }

        private void ShowProdReq()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "ProdReq";
            ApplySectionMeta("생산팀 요청사항", "생산팀의 부자재/수리 요청을 기록하고 조치 결과를 관리합니다.");
            UpdateNavSelection("ProdReq");

            string username = SessionManager.CurrentUsername ?? "";
            if (!string.IsNullOrEmpty(username)) DatabaseHelper.MarkProdReqAsRead(username);
            _unreadReqCount = 0; UpdateBadge(); ToastNotification.Visibility = Visibility.Collapsed;

            if (_prodReqView == null) _prodReqView = new ProdReqView();
            else _prodReqView.TryRefresh();
            MainContent.Content = _prodReqView;
            HideAllHeaderButtons();
            BtnCommandNewReq.Visibility = Visibility.Visible;
        }

        private void ShowSchedule()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "Schedule";
            ApplySectionMeta("스케줄보드", "생산 라인별 스케줄 및 레시피를 관리합니다.");
            UpdateNavSelection("Schedule");
            if (_scheduleBoardView == null) _scheduleBoardView = new ScheduleBoardView();
            MainContent.Content = _scheduleBoardView;
            HideAllHeaderButtons();
            BtnCommandRecipeManage.Visibility = Visibility.Visible; BtnCommandCapture.Visibility = Visibility.Visible;
            BtnCommandMultiCapture.Visibility = Visibility.Visible; BtnCommandUndo.Visibility = Visibility.Visible; BtnCommandReset.Visibility = Visibility.Visible;
            BtnCommandDiLimit.Visibility = SessionManager.IsMasterAdmin ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowTeamSchedule()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "TeamSchedule";
            if (_teamScheduleView == null)
            {
                _teamScheduleView = new TeamScheduleView();
                _teamScheduleView.MonthTextChanged += (monthText) => { if (HeaderMonthYearText != null) HeaderMonthYearText.Text = monthText; };
            }
            else _teamScheduleView.TryRefresh();
            MainContent.Content = _teamScheduleView;
            ApplySectionMeta("세정팀 통합 일정 달력", "근무조 교대, 연차, 교육 등 부서 전체 일정을 한눈에 파악합니다.");
            UpdateNavSelection("TeamSchedule");
            HideAllHeaderButtons();
            if (HeaderMonthYearText != null) HeaderMonthYearText.Text = _teamScheduleView.CurrentMonthText;
            if (HeaderCalendarControlArea != null) HeaderCalendarControlArea.Visibility = Visibility.Visible;
        }

        private void ShowQuotation()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "Quotation";
            if (_quotationView == null) _quotationView = new QuotationView();
            else _quotationView.TryRefresh();
            MainContent.Content = _quotationView;
            ApplySectionMeta("업체 견적서", "거래처별 견적서를 작성하고 단가를 일괄 관리합니다.");
            UpdateNavSelection("Quotation");
            HideAllHeaderButtons();
        }

        private void ShowWeeklyReport()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "WeeklyReport";
            if (_weeklyReportView == null) _weeklyReportView = new WeeklyReportView();
            else _weeklyReportView.TryRefresh();
            MainContent.Content = _weeklyReportView;
            ApplySectionMeta("주간보고", "부서 주간보고 내역을 관리하고 지난 업무를 팔로업합니다.");
            UpdateNavSelection("WeeklyReport");
            HideAllHeaderButtons();
            BtnCommandNotice.Content = "보고용 표 보기"; BtnCommandNotice.Visibility = Visibility.Visible;
            BtnCommandSecondary.Content = "변경사항 저장"; BtnCommandSecondary.Visibility = Visibility.Visible;
        }

        private void ShowPersonalMemo()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "PersonalMemo";
            if (_personalMemoView == null) _personalMemoView = new PersonalMemoView();
            else _personalMemoView.TryRefresh();
            MainContent.Content = _personalMemoView;
            ApplySectionMeta("개인 메모장", "개인 업무 메모를 작성하고 관리합니다.");
            UpdateNavSelection("PersonalMemo");
            HideAllHeaderButtons();
        }

        private void ShowPersonalTask()
        {
            _currentViewName = "PersonalTask";
            ApplySectionMeta("생산 미팅", "생산 관련 미팅 및 협의 내용을 관리합니다.");
            if (_productionMeetingView == null) _productionMeetingView = new ProductionMeetingView();
            else _productionMeetingView.TryRefresh();
            MainContent.Content = _productionMeetingView;
            UpdateNavSelection("PersonalTask");
            HideAllHeaderButtons();
            BtnCommandSecondary.Content = "변경사항 저장"; BtnCommandSecondary.Visibility = Visibility.Visible;
        }

        private void ShowEquipAnalysis()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "EquipAnalysis";
            ApplySectionMeta("설비 ICP-MS", "ICP-MS 설비별 분석 데이터를 확인합니다.");
            UpdateNavSelection("EquipAnalysis");
            if (_equipmentAnalysisView == null) _equipmentAnalysisView = new EquipmentAnalysisView();
            MainContent.Content = _equipmentAnalysisView;
            HideAllHeaderButtons();
        }

        private void ShowFieldInventory()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "FieldInventory";
            ApplySectionMeta("재고관리", "현장 소모품·자재 재고 현황을 관리합니다. 현재재고 ≤ 적정재고이면 빨간색으로 표시됩니다.");
            UpdateNavSelection("FieldInventory");
            if (_fieldInventoryView == null) _fieldInventoryView = new FieldInventoryView();
            MainContent.Content = _fieldInventoryView;
            HideAllHeaderButtons();
        }

        private void ShowFieldChecklist()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "FieldChecklist";
            ApplySectionMeta("체크시트", "NFC/QR 기반 현장 체크시트를 등록·조회·출력합니다.");
            UpdateNavSelection("FieldChecklist");
            if (_fieldChecklistView == null) _fieldChecklistView = new FieldChecklistView();
            else _fieldChecklistView.RefreshDashboardCounters();
            MainContent.Content = _fieldChecklistView;
            HideAllHeaderButtons();
        }

        private void ShowMaterialLogistics()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "MaterialLogistics";
            ApplySectionMeta("자재물류 일정 현황", "천안사업장 자재 & 물류 배차 일정을 관리합니다.");
            UpdateNavSelection("MaterialLogistics");
            if (_materialLogisticsView == null) _materialLogisticsView = new MaterialLogisticsView();
            MainContent.Content = _materialLogisticsView;
            HideAllHeaderButtons();
        }

        private void ShowProductionBoard()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "ProductionBoard";
            ApplySectionMeta("생산 현황판", "주간/야간 포장 수량 및 팀 구성을 관리합니다.");
            UpdateNavSelection("ProductionBoard");
            if (_productionBoardView == null) _productionBoardView = new ProductionBoardView();
            MainContent.Content = _productionBoardView;
            HideAllHeaderButtons();
        }

        private void ShowDongtanLogistics()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "DongtanLogistics";
            ApplySectionMeta("동탄 물류 현황판", "동탄 물류 배차 및 반입/반출 물량을 관리합니다.");
            UpdateNavSelection("DongtanLogistics");
            if (_dongtanLogisticsView == null) _dongtanLogisticsView = new DongtanLogisticsView();
            MainContent.Content = _dongtanLogisticsView;
            HideAllHeaderButtons();
        }

        private void ShowDispatchCert()
        {
            if (!TryNavigateAway()) return;
            _currentViewName = "DispatchCert";
            ApplySectionMeta("반출등록 성적서 생성", "반출등록 시트 데이터를 기준으로 템플릿 성적서를 수량만큼 자동 생성하고 생성이력을 기록합니다.");
            UpdateNavSelection("DispatchCert");
            if (_dispatchCertificateBatchView == null) _dispatchCertificateBatchView = new DispatchCertificateBatchView();
            MainContent.Content = _dispatchCertificateBatchView;
            HideAllHeaderButtons();
        }

        private void BtnCommandNotice_Click(object sender, RoutedEventArgs e) { if (MainContent.Content is HandoverView hv) hv.OpenNoticeModal(); else if (MainContent.Content is WeeklyReportView wr) wr.ShowReportTable(); }
        private void BtnCommandSecondary_Click(object sender, RoutedEventArgs e) { if (MainContent.Content is HandoverView hv) hv.OpenDoneModal(); else if (MainContent.Content is WeeklyReportView wr) wr.SaveReportChanges(); else if (MainContent.Content is ProductionMeetingView pm) pm.SaveReportChanges(); }
        private void BtnCommandRecipeManage_Click(object sender, RoutedEventArgs e) => _scheduleBoardView?.OpenRecipeManager();
        private void BtnCommandDiLimit_Click(object sender, RoutedEventArgs e) => _scheduleBoardView?.OpenDiLimitSettings();
        private void BtnCommandCapture_Click(object sender, RoutedEventArgs e) => _scheduleBoardView?.CaptureBoard();
        private void BtnCommandMultiCapture_Click(object sender, RoutedEventArgs e) => _scheduleBoardView?.MultiCaptureBoard();
        private void BtnCommandUndo_Click(object sender, RoutedEventArgs e) => _scheduleBoardView?.UndoAction();
        private void BtnCommandReset_Click(object sender, RoutedEventArgs e) => _scheduleBoardView?.ResetAll();
        private void BtnCommandNewReq_Click(object sender, RoutedEventArgs e) => _prodReqView?.OpenRegisterModal();
        private void HeaderPrevMonth_Click(object sender, RoutedEventArgs e) => _teamScheduleView?.GoPrevMonth();
        private void HeaderNextMonth_Click(object sender, RoutedEventArgs e) => _teamScheduleView?.GoNextMonth();
        private void HeaderToday_Click(object sender, RoutedEventArgs e) => _teamScheduleView?.GoToday();
        private void HeaderCreatePattern_Click(object sender, RoutedEventArgs e) => _teamScheduleView?.CreatePattern();
        private void HeaderRegisterSchedule_Click(object sender, RoutedEventArgs e) => _teamScheduleView?.RegisterSchedule();

        private Expander? _activeExpander;   // 현재 활성(펼침 강조) 그룹 — 그룹이 바뀔 때만 애니메이션

        private void UpdateNavSelection(string viewName)
        {
            _isUpdatingNav = true;

            var mainNormal = (Style)FindResource("ErpMainButtonStyle"); var mainSelected = (Style)FindResource("ErpMainButtonSelectedStyle");
            var subNormal = (Style)FindResource("ErpSubButtonStyle"); var subSelected = (Style)FindResource("ErpSubButtonSelectedStyle");
            var expNormal = (Style)FindResource("SidebarExpanderStyle"); var expActive = (Style)FindResource("SidebarExpanderActiveStyle");

            BtnNavPortal.Style = mainNormal; BtnNavReport.Style = subNormal; BtnNavHandover.Style = subNormal; BtnNavWeeklyHandover.Style = subNormal; BtnNavProdReq.Style = subNormal;
            BtnNavTeamSchedule.Style = subNormal; BtnNavSchedule.Style = subNormal; BtnNavWeeklyReport.Style = subNormal; BtnNavPersonalTask.Style = subNormal; BtnNavDispatchCert.Style = subNormal;
            BtnNavPersonalMemo.Style = subNormal; BtnNavFieldChecklist.Style = subNormal; BtnNavFieldInventory.Style = subNormal; BtnNavQuotation.Style = subNormal;
            if (BtnNavEquipAnalysis != null) BtnNavEquipAnalysis.Style = subNormal;
            if (BtnNavEduDashboard != null) BtnNavEduDashboard.Style = subNormal;
            if (BtnNavWorkAssignment != null) BtnNavWorkAssignment.Style = subNormal;
            if (BtnNavBrokenMgmt != null) BtnNavBrokenMgmt.Style = subNormal;
            if (BtnNavDocSearch != null) BtnNavDocSearch.Style = subNormal;
            if (BtnNavWfConverter != null) BtnNavWfConverter.Style = subNormal;
            if (BtnNavMaterialLogistics != null) BtnNavMaterialLogistics.Style = subNormal;
            if (BtnNavProductionBoard != null) BtnNavProductionBoard.Style = subNormal;
            if (BtnNavDongtanLogistics != null) BtnNavDongtanLogistics.Style = subNormal;

            // 이 화면이 속한 활성 그룹(Expander) 결정
            Expander? target = viewName switch
            {
                "Report" or "DispatchCert" or "DocSearch" or "WfConverter" => ExpanderEtc,
                "Handover" or "WeeklyHandover" or "ProdReq" or "Schedule" or "PersonalTask" => ExpanderProduction,
                "TeamSchedule" or "PersonalMemo" => ExpanderAttendance,
                "Quotation" or "WeeklyReport" or "EduDashboard" or "WorkAssignment" or "BrokenMgmt" => ExpanderOffice,
                "FieldChecklist" or "FieldInventory" or "EquipAnalysis" => ExpanderFieldInspection,
                "MaterialLogistics" or "ProductionBoard" or "DongtanLogistics" => ExpanderStatusBoard,
                _ => null
            };

            // 서브버튼 선택 강조 (버튼은 출렁임 없음 — 매번 갱신)
            switch (viewName)
            {
                case "Portal": BtnNavPortal.Style = mainSelected; break;
                case "Report": BtnNavReport.Style = subSelected; break;
                case "Handover": BtnNavHandover.Style = subSelected; break;
                case "WeeklyHandover": BtnNavWeeklyHandover.Style = subSelected; break;
                case "ProdReq": BtnNavProdReq.Style = subSelected; break;
                case "Schedule": BtnNavSchedule.Style = subSelected; break;
                case "TeamSchedule": BtnNavTeamSchedule.Style = subSelected; break;
                case "Quotation": BtnNavQuotation.Style = subSelected; break;
                case "WeeklyReport": BtnNavWeeklyReport.Style = subSelected; break;
                case "PersonalTask": BtnNavPersonalTask.Style = subSelected; break;
                case "DispatchCert": BtnNavDispatchCert.Style = subSelected; break;
                case "PersonalMemo": BtnNavPersonalMemo.Style = subSelected; break;
                case "FieldChecklist": BtnNavFieldChecklist.Style = subSelected; break;
                case "FieldInventory": BtnNavFieldInventory.Style = subSelected; break;
                case "EquipAnalysis": if (BtnNavEquipAnalysis != null) BtnNavEquipAnalysis.Style = subSelected; break;
                case "EduDashboard": if (BtnNavEduDashboard != null) BtnNavEduDashboard.Style = subSelected; break;
                case "WorkAssignment": if (BtnNavWorkAssignment != null) BtnNavWorkAssignment.Style = subSelected; break;
                case "BrokenMgmt": if (BtnNavBrokenMgmt != null) BtnNavBrokenMgmt.Style = subSelected; break;
                case "DocSearch": if (BtnNavDocSearch != null) BtnNavDocSearch.Style = subSelected; break;
                case "WfConverter": if (BtnNavWfConverter != null) BtnNavWfConverter.Style = subSelected; break;
                case "MaterialLogistics": if (BtnNavMaterialLogistics != null) BtnNavMaterialLogistics.Style = subSelected; break;
                case "ProductionBoard": if (BtnNavProductionBoard != null) BtnNavProductionBoard.Style = subSelected; break;
                case "DongtanLogistics": if (BtnNavDongtanLogistics != null) BtnNavDongtanLogistics.Style = subSelected; break;
            }

            // Expander 스타일은 '활성 그룹이 바뀔 때만' 변경 → 같은 그룹 내 하위 메뉴 이동 시
            // 접혔다 펴지는 '출렁임' 제거. (그룹을 새로 열 때만 펼침 애니메이션 재생)
            if (target != _activeExpander)
            {
                if (_activeExpander != null) _activeExpander.Style = expNormal;
                if (target != null)
                {
                    target.Style = expActive;
                    if (_isSidebarOpen) ForceExpand(target);
                }
                _activeExpander = target;
            }

            _isUpdatingNav = false;
        }

        // Style 재할당으로 ControlTemplate이 새로 적용되면 슬라이드/Chevron 애니메이션 트리거가
        // 재실행되지 않아 IsExpanded=true 여도 하위 메뉴가 보이지 않는 문제가 있어,
        // false→true로 강제 토글해 진입 애니메이션을 다시 재생시킨다.
        // 새 Style의 ControlTemplate은 비동기로 적용되므로, true로 되돌리는 작업은
        // 레이아웃이 갱신된 뒤(Loaded 우선순위)로 미뤄야 새 템플릿에서 애니메이션이 재생된다.
        private void ForceExpand(Expander expander)
        {
            expander.IsExpanded = false;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                bool prev = _isUpdatingNav;
                _isUpdatingNav = true;
                expander.IsExpanded = true;
                _isUpdatingNav = prev;
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private static string GetAppVersion()
        {
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            if (v == null) return "v-";
#if DEBUG
            return $"v{v.Major}.{v.Minor}.{v.Build} (dev)";
#else
            return $"v{v.Major}.{v.Minor}.{v.Build}";
#endif
        }
    }
}