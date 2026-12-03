package dev.oderyn.ctrldesk;

import android.app.job.JobInfo;
import android.app.job.JobParameters;
import android.app.job.JobScheduler;
import android.app.job.JobService;
import android.content.ComponentName;
import android.content.Context;

import java.time.YearMonth;

public final class SyncJob extends JobService {
    private static final int JOB = 0x4344;

    static void schedule(Context c) {
        JobScheduler jobs = c.getSystemService(JobScheduler.class);
        if (jobs == null) return;
        if (!DeskStore.get(c).paired()) {
            jobs.cancel(JOB);
            return;
        }
        if (jobs.getPendingJob(JOB) == null)
            jobs.schedule(
                    new JobInfo.Builder(JOB, new ComponentName(c, SyncJob.class))
                            .setPersisted(true)
                            .setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY)
                            .setPeriodic(15 * 60_000L)
                            .build());
    }

    @Override
    public boolean onStartJob(JobParameters params) {
        SyncEngine.request(this, YearMonth.now(), () -> jobFinished(params, false));
        return true;
    }

    @Override
    public boolean onStopJob(JobParameters params) {
        return true;
    }
}
