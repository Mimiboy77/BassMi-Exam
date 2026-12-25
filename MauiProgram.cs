using CommunityToolkit.Maui;
using Microsoft.Extensions.Logging;
using Syncfusion.Maui.Toolkit.Hosting;

namespace BassMi_Exam
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .UseMauiCommunityToolkit()
                .ConfigureSyncfusionToolkit()
                .ConfigureMauiHandlers(handlers =>
                {
#if WINDOWS
    				Microsoft.Maui.Controls.Handlers.Items.CollectionViewHandler.Mapper.AppendToMapping("KeyboardAccessibleCollectionView", (handler, view) =>
    				{
    					handler.PlatformView.SingleSelectionFollowsFocus = false;
    				});

    				Microsoft.Maui.Handlers.ContentViewHandler.Mapper.AppendToMapping(nameof(Pages.Controls.CategoryChart), (handler, view) =>
    				{
    					if (view is Pages.Controls.CategoryChart && handler.PlatformView is Microsoft.Maui.Platform.ContentPanel contentPanel)
    					{
    						contentPanel.IsTabStop = true;
    					}
    				});
#endif
                })
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                    fonts.AddFont("SegoeUI-Semibold.ttf", "SegoeSemibold");
                    fonts.AddFont("FluentSystemIcons-Regular.ttf", FluentUI.FontFamily);
                });

#if DEBUG
    		builder.Logging.AddDebug();
    		builder.Services.AddLogging(configure => configure.AddDebug());
#endif

            builder.Services.AddSingleton<ProjectRepository>();
            builder.Services.AddSingleton<TaskRepository>();
            builder.Services.AddSingleton<CategoryRepository>();
            builder.Services.AddSingleton<TagRepository>();
            builder.Services.AddSingleton<SeedDataService>();
            builder.Services.AddSingleton<ModalErrorHandler>();
            builder.Services.AddSingleton<MainPageModel>();
            builder.Services.AddSingleton<ProjectListPageModel>();
            builder.Services.AddSingleton<ManageMetaPageModel>();
            builder.Services.AddSingleton<OfflineDemoExamService>();
            builder.Services.AddSingleton(SupabaseBackendOptions.Production);
            builder.Services.AddSingleton<HttpClient>();
            builder.Services.AddSingleton<SupabaseAuthService>();
            builder.Services.AddSingleton<ReleasedQuestionSyncService>();
            builder.Services.AddTransient<LoginPage>();
            builder.Services.AddTransient<LoginPageModel>();
            builder.Services.AddTransient<AdminUsersPage>();
            builder.Services.AddTransient<AdminUsersPageModel>();
            builder.Services.AddTransient<AdminQuestionsPage>();
            builder.Services.AddTransient<AdminQuestionsPageModel>();
            builder.Services.AddTransient<TeacherQuestionsPage>();
            builder.Services.AddTransient<TeacherQuestionsPageModel>();
            builder.Services.AddTransient<AdminExamsPage>();
            builder.Services.AddTransient<AdminExamsPageModel>();
            builder.Services.AddTransient<StudentExamsPage>();
            builder.Services.AddTransient<StudentExamsPageModel>();
            builder.Services.AddTransient<OnlineExamPage>();
            builder.Services.AddTransient<OnlineExamPageModel>();
            builder.Services.AddTransient<AdminMorePage>();
            builder.Services.AddTransient<AdminMorePageModel>();
            builder.Services.AddTransient<StudentDashboardPage>();
            builder.Services.AddTransient<StudentDashboardPageModel>();

            builder.Services.AddTransientWithShellRoute<ProjectDetailPage, ProjectDetailPageModel>("project");
            builder.Services.AddTransientWithShellRoute<TaskDetailPage, TaskDetailPageModel>("task");
            builder.Services.AddTransientWithShellRoute<ExamInstructionsPage, ExamInstructionsPageModel>("instructions");
            builder.Services.AddTransientWithShellRoute<SubjectCombinationPage, SubjectCombinationPageModel>("subjects");
            builder.Services.AddTransientWithShellRoute<TeacherQuestionsPage, TeacherQuestionsPageModel>("teacherquestions");
            builder.Services.AddTransientWithShellRoute<StudentExamsPage, StudentExamsPageModel>("studentexams");
            builder.Services.AddTransientWithShellRoute<OnlineExamPage, OnlineExamPageModel>("onlineexam");
            builder.Services.AddTransientWithShellRoute<MockExamPage, FullMockExamPageModel>("mock");
            builder.Services.AddTransientWithShellRoute<ResultPage, ResultPageModel>("result");
            builder.Services.AddTransientWithShellRoute<ChangePasswordPage, ChangePasswordPageModel>("changepassword");
            builder.Services.AddTransientWithShellRoute<RoleAccessPage, RoleAccessPageModel>("roleaccess");
            builder.Services.AddTransientWithShellRoute<AdminSubjectsPage, AdminSubjectsPageModel>("AdminSubjects");
            builder.Services.AddTransientWithShellRoute<AdminResultsPage, AdminResultsPageModel>("AdminResults");
            builder.Services.AddTransientWithShellRoute<AdminSettingsPage, AdminSettingsPageModel>("adminsettings");
            builder.Services.AddTransientWithShellRoute<AdminAnnouncementsPage, AdminAnnouncementsPageModel>("adminannouncements");
            builder.Services.AddTransientWithShellRoute<AdminReportsPage, AdminReportsPageModel>("adminreports");
            builder.Services.AddTransientWithShellRoute<AdminMorePage, AdminMorePageModel>("AdminMorePage");
            builder.Services.AddTransientWithShellRoute<ProfilePage, ProfilePageModel>("profile");
            builder.Services.AddTransientWithShellRoute<StudentHistoryPage, StudentHistoryPageModel>("history");
            builder.Services.AddTransientWithShellRoute<StudentNotificationsPage, StudentNotificationsPageModel>("notifications");
            builder.Services.AddTransientWithShellRoute<SavedQuestionsPage, SavedQuestionsPageModel>("savedquestions");

            return builder.Build();
        }
    }
}
