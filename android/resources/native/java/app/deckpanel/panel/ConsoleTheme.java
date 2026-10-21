package app.deckpanel.panel;

import android.content.res.ColorStateList;
import android.graphics.Color;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.TextView;

/** Shared visual language for native widget configuration screens. */
final class ConsoleTheme {
    static void apply(View view) {
        view.setBackgroundColor(Color.rgb(34, 33, 39));
        if (view instanceof TextView) ((TextView) view).setTextColor(Color.rgb(241, 238, 247));
        if (view instanceof EditText) {
            ((EditText) view).setHintTextColor(Color.rgb(171, 164, 185));
            view.setBackgroundTintList(ColorStateList.valueOf(Color.rgb(165, 67, 245)));
        }
        if (view instanceof Button) {
            view.setBackgroundTintList(ColorStateList.valueOf(Color.rgb(165, 67, 245)));
            ((Button) view).setMinHeight((int) (48 * view.getResources().getDisplayMetrics().density));
        }
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++) apply(group.getChildAt(i));
        }
    }
}
