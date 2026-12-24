package io.github.rehaan92.afterglow

import android.service.notification.NotificationListenerService

/** Exists only so that Android lets the app see what is playing. It deliberately reads no notifications. */
class SongAccess : NotificationListenerService()
